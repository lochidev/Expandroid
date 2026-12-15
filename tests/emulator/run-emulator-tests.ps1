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
$deadline = (Get-Date).AddMinutes(10)   # first cold boot of a Play image is slow
while ((& $adb shell getprop sys.boot_completed 2>$null) -ne "1") {
    if ((Get-Date) -gt $deadline) { throw "Emulator did not finish booting in 10 minutes" }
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
    # -p:RuntimeIdentifiers overrides an unconditional <RuntimeIdentifiers> (e.g. arm-only) in the csproj,
    # otherwise the APK has no x86_64 code and the emulator refuses it (INSTALL_FAILED_NO_MATCHING_ABIS).
    dotnet build $appProject -f $Framework -c Debug -r $Rid "-p:RuntimeIdentifiers=$Rid" -p:EmbedAssembliesIntoApk=true -p:AndroidPackageFormat=apk -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Expandroid build failed" }
    Write-Host "Building TestHost..."
    dotnet build $hostProject -c Debug -r $Rid "-p:RuntimeIdentifiers=$Rid" -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "TestHost build failed" }
}
$appApk = Find-Apk (Join-Path $repo "src\bin\Debug") $appPackage
$hostApk = Find-Apk (Join-Path $PSScriptRoot "TestHost\bin\Debug") $hostPackage
if (-not $appApk -or -not $hostApk) { throw "APK not found; run without -SkipBuild" }

function Install-Apk([string]$path) {
    # --no-streaming: the default streamed install can hang forever on older Android (seen on 7.1)
    # even though the package was installed. Also never wait longer than 3 minutes.
    $log = Join-Path $env:TEMP "expandroid-install.log"
    $p = Start-Process -FilePath $adb -ArgumentList @("install", "--no-streaming", "-r", "-t", "-g", "`"$path`"") `
        -NoNewWindow -PassThru -RedirectStandardOutput $log -RedirectStandardError "$log.err"
    if (-not $p.WaitForExit(180000)) { $p.Kill(); throw "adb install timed out: $path" }
    $out = (Get-Content $log, "$log.err" -Raw -ErrorAction SilentlyContinue) -join "`n"
    if ($out -notmatch "Success") { throw "adb install failed for $path`n$out" }
}
Write-Host "Installing $($appApk.Name) and $($hostApk.Name)..."
Install-Apk $appApk.FullName
Install-Apk $hostApk.FullName

# ---------------------------------------------------------------- accessibility service
$component = [regex]::Match((Invoke-DeviceShell "dumpsys package $appPackage"), "$appPackage/[\w\.]+ExpanderAccessibilityservice").Value
if (-not $component) { throw "Could not find Expandroid's accessibility service in dumpsys" }
function Get-OtherServices {
    $enabled = (Invoke-DeviceShell "settings get secure enabled_accessibility_services").Trim()
    if (-not $enabled -or $enabled -eq "null") { return @() }
    return @($enabled -split ":" | Where-Object { $_ -and $_ -ne $component })
}
function Enable-Expandroid {
    $value = (@(Get-OtherServices) + $component) -join ":"
    Invoke-DeviceShell "settings put secure enabled_accessibility_services $value" | Out-Null
    Invoke-DeviceShell "settings put secure accessibility_enabled 1" | Out-Null
    $deadline = (Get-Date).AddSeconds(30)
    while ((Invoke-DeviceShell "dumpsys accessibility") -notmatch "ExpanderAccessibilityservice") {
        if ((Get-Date) -gt $deadline) { throw "Accessibility service did not bind" }
        Start-Sleep -Seconds 1
    }
    Start-Sleep -Seconds 2
}
function Disable-Expandroid {
    $others = @(Get-OtherServices)
    if ($others.Count -gt 0) { Invoke-DeviceShell "settings put secure enabled_accessibility_services $($others -join ':')" | Out-Null }
    else { Invoke-DeviceShell "settings delete secure enabled_accessibility_services" | Out-Null }
    Start-Sleep -Seconds 1
}
Enable-Expandroid
Write-Host "Accessibility service enabled: $component"

# ---------------------------------------------------------------- import config (IMPORT_CONFIG broadcast)
function Invoke-DeviceScript([string]$script) {
    # runs a multi-line sh script on the device (avoids host/adb/sh quoting problems)
    $local = Join-Path $env:TEMP "expandroid-test.sh"
    [System.IO.File]::WriteAllText($local, $script.Replace("`r`n", "`n"))
    Invoke-Adb push $local /data/local/tmp/expandroid-test.sh | Out-Null
    return Invoke-DeviceShell "sh /data/local/tmp/expandroid-test.sh"
}
function Push-Yaml([string]$yaml) {
    $local = Join-Path $env:TEMP "expandroid-test.yml"
    [System.IO.File]::WriteAllText($local, $yaml.Replace("`r`n", "`n"))
    Invoke-Adb push $local /data/local/tmp/expandroid-test.yml | Out-Null
}
function Send-ImportFromShell([string]$yaml, [string]$token) {
    # what Tasker's "Send Intent" does: an explicit broadcast with no sender identity
    Push-Yaml $yaml
    $tokenArg = if ($token) { "--es token '$token'" } else { "" }
    Invoke-DeviceScript "am broadcast -f 32 -a $appPackage.IMPORT_CONFIG -n $appPackage/$appPackage.ConfigImportReceiver --es config_string `"`$(cat /data/local/tmp/expandroid-test.yml)`" $tokenArg"
}
function Send-ImportFromApp([string]$yaml, [string]$token) {
    # the TestHost app sends it and (Android 14+) shares its identity; it is not on the allow-list
    Push-Yaml $yaml
    $tokenArg = if ($token) { "--es send_token '$token'" } else { "" }
    Invoke-DeviceScript "am start -n $hostActivity --es send_config `"`$(cat /data/local/tmp/expandroid-test.yml)`" $tokenArg" | Out-Null
}
function Get-StoredRules { return ((& $adb shell run-as $appPackage cat files/keywords.json 2>$null) -join "`n") }

Send-ImportFromShell ([System.IO.File]::ReadAllText((Join-Path $PSScriptRoot "test-config.yml"))) | Write-Host
Start-Sleep -Seconds 2
$stored = Get-StoredRules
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
        $outcome = @(& $body)[-1]   # the last thing a test returns is its result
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

# ---------------------------------------------------------------- regressions for closed issues
Test-Case "#2 trigger after a line break expands" {
    Send-Text "line1"
    Invoke-DeviceShell "input keyevent KEYCODE_ENTER" | Out-Null
    Send-Text ":tst"
    Expect "line1`nTest passed"
}

Test-Case "#9 'll' does not replace the ll inside Hello" {
    Send-Text "Hello there ll"
    Expect "Hello there LILY"
}

Test-Case "#19 trigger containing commas" {
    Send-Text "x ,,t"
    Expect "x comma"
}

Test-Case "#4 negative date offset (yesterday)" {
    $yesterday = (Invoke-DeviceShell 'date -d @$(( $(date +%s) - 86400 )) +%Y-%m-%d').Trim()
    Send-Text "y :yday"
    Expect "y $yesterday"
}

Test-Case "#38 trigger typed in the middle of text expands, caret stays after it" {
    Send-Text "aaa bbb"
    Wait-ForText "aaa bbb" | Out-Null
    Invoke-DeviceShell "input keyevent 21 21 21 21" | Out-Null   # caret after "aaa"
    Send-Text " :tst"
    $mid = Wait-ForText "aaa Test passed bbb"
    if ($mid -cne "aaa Test passed bbb") { return @{ Passed = $false; Detail = "got '$mid'" } }
    Start-Sleep -Milliseconds 800
    Send-Text "X"
    Expect "aaa Test passedX bbb"
}

# ---------------------------------------------------------------- automatic import (Tasker / MacroDroid)
$api = [int](Invoke-DeviceShell "getprop ro.build.version.sdk").Trim()
$prefsFile = "shared_prefs/${appPackage}_preferences.xml"   # MAUI Preferences.Default = Android default shared preferences
function Set-ImportSecret([string]$code) {
    # the app caches preferences in memory, so stop it, edit the file, and let the service restart it
    Disable-Expandroid
    Invoke-DeviceShell "am force-stop $appPackage" | Out-Null
    if ($code) {
        $xml = "<?xml version='1.0' encoding='utf-8' standalone='yes' ?>`n<map>`n    <string name=`"importToken`">$code</string>`n</map>`n"
        $local = Join-Path $env:TEMP "expandroid-prefs.xml"
        [System.IO.File]::WriteAllText($local, $xml)
        Invoke-Adb push $local /data/local/tmp/expandroid-prefs.xml | Out-Null
        Invoke-DeviceScript "cat /data/local/tmp/expandroid-prefs.xml | run-as $appPackage sh -c 'mkdir -p shared_prefs && cat > $prefsFile'" | Out-Null
    }
    else {
        Invoke-DeviceScript "run-as $appPackage rm -f $prefsFile" | Out-Null
    }
    Enable-Expandroid
}
function Rule([string]$trigger, [string]$text) { "matches:`n  - trigger: `"$trigger`"`n    replace: `"$text`"`n" }
function Expect-Imported([string]$trigger, [bool]$shouldExist) {
    $deadline = (Get-Date).AddSeconds(6)
    do {
        $has = (Get-StoredRules) -match [regex]::Escape($trigger)
        if ($has -eq $shouldExist) { break }
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $deadline)
    return @{ Passed = ($has -eq $shouldExist); Detail = "$trigger stored: $has (expected $shouldExist)" }
}

Test-Case "Tasker import (no secret, no sender identity) applies without restart" {
    Set-ImportSecret ""
    Send-ImportFromShell (Rule ":tka" "TASKER A") | Out-Null
    $stored = Expect-Imported ":tka" $true
    if (-not $stored.Passed) { return $stored }
    Reset-Field
    Send-Text "t :tka"
    Expect "t TASKER A"
}

if ($api -ge 34) {
    Test-Case "identified sender not on the allow-list is rejected (Android 14+)" {
        Send-ImportFromApp (Rule ":tkb" "B") ""
        Start-Sleep -Seconds 3
        Expect-Imported ":tkb" $false
    }
}

Test-Case "with a secret set, import without the token is rejected" {
    Set-ImportSecret "s3cret-code"
    Send-ImportFromShell (Rule ":tkc" "C") "" | Out-Null
    Start-Sleep -Seconds 3
    Expect-Imported ":tkc" $false
}

Test-Case "with a secret set, a wrong token is rejected" {
    Send-ImportFromShell (Rule ":tkd" "D") "wrong-code" | Out-Null
    Start-Sleep -Seconds 3
    Expect-Imported ":tkd" $false
}

Test-Case "with a secret set, Tasker with the right token imports and expands" {
    Send-ImportFromShell (Rule ":tke" "TASKER E") "s3cret-code" | Out-Null
    $stored = Expect-Imported ":tke" $true
    if (-not $stored.Passed) { return $stored }
    Reset-Field
    Send-Text "t :tke"
    Expect "t TASKER E"
}

if ($api -ge 34) {
    Test-Case "identified sender with the right token is accepted (Android 14+)" {
        Send-ImportFromApp (Rule ":tkf" "F") "s3cret-code"
        Expect-Imported ":tkf" $true
    }
}

Set-ImportSecret ""   # leave the device as we found it

# ---------------------------------------------------------------- summary
$failed = @($results | Where-Object { -not $_.Passed }).Count
Write-Host ""
Write-Host ("{0} passed, {1} failed" -f ($results.Count - $failed), $failed)
if ($startedEmulator -and -not $KeepEmulator) {
    Write-Host "Stopping the emulator this script started..."
    & $adb emu kill | Out-Null
}
exit $failed
