<#
.SYNOPSIS
    End-to-end tests for Expandroid on an Android emulator.

.DESCRIPTION
    Uses only the Android SDK (adb, emulator) and the .NET SDK. It:
      1. starts the AVD (unless a device is already connected) and waits for boot,
      2. builds and installs Expandroid and the TestHost app (self-contained debug APKs),
      3. turns on Expandroid's accessibility service through adb (no taps needed),
      4. imports test-config.yml through the public IMPORT_CONFIG broadcast (the Tasker path, #55/#69),
      5. types into TestHost's text box with "adb shell input text" and checks what Expandroid
         turned the text into. TestHost reports its text to logcat, so uiautomator is never used.

    Run from any folder:
        pwsh tests/emulator/run-emulator-tests.ps1                # build, install, test
        pwsh tests/emulator/run-emulator-tests.ps1 -SkipBuild     # reuse the last build
        pwsh tests/emulator/run-emulator-tests.ps1 -Avd api37 -KeepEmulator

    Exit code = number of failed tests (0 = all passed).

.NOTES
    Debug builds only: they are debuggable, which lets the script read keywords.json with run-as
    to confirm the import landed.
#>
[CmdletBinding()]
param(
    [string]$Avd = "api37",
    [string]$Sdk = $(if ($env:ANDROID_HOME) { $env:ANDROID_HOME } elseif ($env:ANDROID_SDK_ROOT) { $env:ANDROID_SDK_ROOT } else { "C:\Program Files (x86)\Android\android-sdk" }),
    [string]$Framework,              # default: the android TFM in src/Expandroid.csproj
    [string]$Rid = "android-x64",    # emulator ABI (x86_64 images)
    [switch]$SkipBuild,
    [switch]$KeepEmulator,           # leave an emulator this script started running
    [int]$TimeoutSeconds = 12
)

$ErrorActionPreference = "Stop"
$repo = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$adb = Join-Path $Sdk "platform-tools\adb.exe"
$emulatorExe = Join-Path $Sdk "emulator\emulator.exe"
$appPackage = "com.dingleinc.texttoolspro"
$hostPackage = "com.expandroid.testhost"
$hostActivity = "$hostPackage/.MainActivity"
foreach ($tool in $adb, $emulatorExe) { if (-not (Test-Path $tool)) { throw "Not found: $tool (pass -Sdk)" } }

function Invoke-Adb {
    # adb wrapper that throws on failure and returns stdout as one string
    $out = & $adb @args 2>&1
    if ($LASTEXITCODE -ne 0) { throw "adb $($args -join ' ') failed:`n$out" }
    return ($out -join "`n")
}
function Invoke-DeviceShell([string]$command) { Invoke-Adb shell $command }

# ---------------------------------------------------------------- device
$startedEmulator = $null
$devices = (& $adb devices) -match "^\S+\s+device$"
if (-not $devices) {
    Write-Host "Starting emulator '$Avd'..."
    $startedEmulator = Start-Process -FilePath $emulatorExe -ArgumentList "-avd", $Avd, "-no-snapshot", "-no-boot-anim", "-no-audio" -PassThru -WindowStyle Minimized
}
& $adb wait-for-device | Out-Null
$deadline = (Get-Date).AddMinutes(5)
while ((& $adb shell getprop sys.boot_completed 2>$null) -ne "1") {
    if ((Get-Date) -gt $deadline) { throw "Emulator did not finish booting in 5 minutes" }
    Start-Sleep -Seconds 2
}
Write-Host "Device ready: Android $(& $adb shell getprop ro.build.version.release) (API $(& $adb shell getprop ro.build.version.sdk))"
Invoke-DeviceShell "input keyevent KEYCODE_WAKEUP; wm dismiss-keyguard" | Out-Null

# ---------------------------------------------------------------- build
function Find-Apk([string]$dir, [string]$package) {
    Get-ChildItem -Path $dir -Recurse -Filter "$package-Signed.apk" -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
}
$appProject = Join-Path $repo "src\Expandroid.csproj"
$hostProject = Join-Path $PSScriptRoot "TestHost\TestHost.csproj"
if (-not $Framework) {
    $Framework = ([xml](Get-Content $appProject -Raw)).Project.PropertyGroup.TargetFrameworks |
        Where-Object { $_ } | ForEach-Object { $_ -split ';' } | Where-Object { $_ -like '*-android*' } | Select-Object -First 1
}
if (-not $SkipBuild) {
    Write-Host "Building Expandroid ($Framework, $Rid)..."
    dotnet build $appProject -f $Framework -c Debug -r $Rid -p:EmbedAssembliesIntoApk=true -p:AndroidPackageFormat=apk -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Expandroid build failed" }
    Write-Host "Building TestHost..."
    dotnet build $hostProject -c Debug -r $Rid -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "TestHost build failed" }
}
$appApk = Find-Apk (Join-Path $repo "src\bin\Debug") $appPackage
$hostApk = Find-Apk (Join-Path $PSScriptRoot "TestHost\bin\Debug") $hostPackage
if (-not $appApk -or -not $hostApk) { throw "APK not found; run without -SkipBuild" }

Write-Host "Installing $($appApk.Name) and $($hostApk.Name)..."
Invoke-Adb install -r -t -g $appApk.FullName | Out-Null
Invoke-Adb install -r -t -g $hostApk.FullName | Out-Null

# ---------------------------------------------------------------- accessibility service
$component = [regex]::Match((Invoke-DeviceShell "dumpsys package $appPackage"), "$appPackage/[\w\.]+ExpanderAccessibilityservice").Value
if (-not $component) { throw "Could not find Expandroid's accessibility service in dumpsys" }
$enabled = (Invoke-DeviceShell "settings get secure enabled_accessibility_services").Trim()
if ($enabled -notlike "*$component*") {
    $value = if ($enabled -and $enabled -ne "null") { "$enabled`:$component" } else { $component }
    Invoke-DeviceShell "settings put secure enabled_accessibility_services $value" | Out-Null
}
Invoke-DeviceShell "settings put secure accessibility_enabled 1" | Out-Null
$deadline = (Get-Date).AddSeconds(30)
while ((Invoke-DeviceShell "dumpsys accessibility") -notmatch "ExpanderAccessibilityservice") {
    if ((Get-Date) -gt $deadline) { throw "Accessibility service did not bind" }
    Start-Sleep -Seconds 1
}
Write-Host "Accessibility service enabled: $component"

# ---------------------------------------------------------------- import config (IMPORT_CONFIG broadcast)
$configFile = Join-Path $PSScriptRoot "test-config.yml"
Invoke-Adb push $configFile /data/local/tmp/expandroid-test.yml | Out-Null
$importScript = @"
am broadcast -f 32 -a $appPackage.IMPORT_CONFIG -n $appPackage/$appPackage.ConfigImportReceiver --es config_string "`$(cat /data/local/tmp/expandroid-test.yml)"
"@
Set-Content -Path (Join-Path $env:TEMP "expandroid-import.sh") -Value $importScript -NoNewline
Invoke-Adb push (Join-Path $env:TEMP "expandroid-import.sh") /data/local/tmp/expandroid-import.sh | Out-Null
Write-Host (Invoke-DeviceShell "sh /data/local/tmp/expandroid-import.sh")
Start-Sleep -Seconds 2
$stored = & $adb shell run-as $appPackage cat files/keywords.json 2>$null
if ($stored -notmatch ":tst") { throw "Import did not reach keywords.json:`n$stored" }
Write-Host "Config imported."

# ---------------------------------------------------------------- helpers
function Get-HostText {
    $line = (& $adb logcat -d -s "EXPTEST:I" 2>$null) | Where-Object { $_ -match "TEXT:" } | Select-Object -Last 1
    if (-not $line) { return $null }
    $b64 = ($line -split "TEXT:", 2)[1].Trim()
    return [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($b64))
}
function Reset-Field {
    Invoke-DeviceShell "am start -n $hostActivity --ez clear true" | Out-Null
    Start-Sleep -Milliseconds 800
    & $adb logcat -c
    Start-Sleep -Milliseconds 300
}
function Send-Text([string]$text) {
    # "input text" takes %s for spaces; single quotes stop the device shell expanding $ and |
    $escaped = $text.Replace(" ", "%s")
    Invoke-DeviceShell "input text '$escaped'" | Out-Null
}
function Wait-ForText([string]$expected, [int]$seconds = $TimeoutSeconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    do {
        $actual = Get-HostText
        if ($actual -ceq $expected) { return $actual }
        Start-Sleep -Milliseconds 400
    } while ((Get-Date) -lt $deadline)
    return $actual
}
function Wait-Quiet([int]$ms = 2500) { Start-Sleep -Milliseconds $ms }

$results = [System.Collections.Generic.List[object]]::new()
function Test-Case([string]$name, [scriptblock]$body) {
    Reset-Field
    try {
        $outcome = & $body
        $results.Add([pscustomobject]@{ Test = $name; Passed = $outcome.Passed; Detail = $outcome.Detail })
    }
    catch {
        $results.Add([pscustomobject]@{ Test = $name; Passed = $false; Detail = "error: $_" })
    }
    $last = $results[-1]
    Write-Host ("{0}  {1}  {2}" -f ($(if ($last.Passed) { "PASS" } else { "FAIL" })), $name, $last.Detail)
}
function Expect([string]$expected) {
    $actual = Wait-ForText $expected
    return @{ Passed = ($actual -ceq $expected); Detail = "expected '$expected', got '$actual'" }
}

# ---------------------------------------------------------------- tests
Invoke-DeviceShell "am start -n $hostActivity" | Out-Null
Start-Sleep -Seconds 2

Test-Case "basic trigger expands" {
    Send-Text "hello :tst"
    Expect "hello Test passed"
}

Test-Case "word trigger waits for a separator" {
    Send-Text "x :wd"
    Wait-Quiet
    $before = Get-HostText
    if ($before -cne "x :wd") { return @{ Passed = $false; Detail = "expanded too early: '$before'" } }
    Send-Text " "
    Expect "x WORD "
}

Test-Case "#69 trigger text inside an earlier word is left alone" {
    Send-Text "assimila mila"
    Expect "assimila Milano"
}

Test-Case "#69 word trigger fires even if its text appears inside an earlier word" {
    # IndexOf found ":wd" inside "x:wdy", saw no separator before it and gave up.
    Send-Text "x:wdy :wd"
    Wait-Quiet 1500
    Send-Text " "
    Expect "x:wdy WORD "
}

Test-Case "#69 right_word waits for a separator" {
    Send-Text "y :rw"
    Wait-Quiet
    $before = Get-HostText
    if ($before -cne "y :rw") { return @{ Passed = $false; Detail = "expanded too early: '$before'" } }
    Send-Text " "
    Expect "y RIGHT "
}

Test-Case "cursor marker from an expansion is still placed" {
    Send-Text "a :cur"
    $mid = Wait-ForText "a <`$|`$>"
    if ($mid -cne "a <`$|`$>") { return @{ Passed = $false; Detail = "expansion missing: '$mid'" } }
    Start-Sleep -Milliseconds 500
    Send-Text "X"
    Expect "a <X>"
}

Test-Case "#61 typing near an existing `$|`$ does not hijack the caret" {
    Send-Text "keep `$|`$ marker"
    Wait-Quiet 4000   # longer than the 3 s window used after real expansions
    Send-Text " more"
    Expect "keep `$|`$ marker more"
}

Test-Case "#63 locale date (%x with locale de-DE)" {
    $today = (Invoke-DeviceShell "date +%d.%m.%Y").Trim()
    Send-Text "d :lde"
    Expect "d $today"
}

# ---------------------------------------------------------------- summary
$failed = @($results | Where-Object { -not $_.Passed }).Count
Write-Host ""
Write-Host ("{0} passed, {1} failed" -f ($results.Count - $failed), $failed)
if ($startedEmulator -and -not $KeepEmulator) {
    Write-Host "Stopping the emulator this script started..."
    & $adb emu kill | Out-Null
}
exit $failed
