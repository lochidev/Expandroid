# Contributing to Expandroid

Thanks for helping! Please **open an issue or comment on one before starting larger work**, so we can agree on the approach first.

## Before you start

- Read [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). Its *Things to know* section lists behaviours of the engine that are easy to break.
- For an app where expansion doesn't work, check first whether another text expander works there. If none does, the app probably doesn't report its text through accessibility, and Expandroid can't fix that ([#16](https://github.com/lochidev/Expandroid/issues/16)).

## Build

Requirements:
- the .NET SDK that matches `<TargetFrameworks>` in `src/Expandroid.csproj` (for example `net10.0-android36.0` → .NET 10),
- the Android workload (`dotnet workload install maui-android`), or Visual Studio with *.NET Multi-platform App UI development*,
- the Android SDK platform for that API level. Visual Studio installs one at `C:\Program Files (x86)\Android\android-sdk`.

```powershell
dotnet build src/Expandroid.csproj -f net10.0-android36.0 -c Debug
```

Release APKs (per ABI, AOT):

```powershell
dotnet publish src/Expandroid.csproj -f net10.0-android36.0 -c Release
```

**Before a release,** raise `ApplicationVersion` in the csproj **and** `android:versionCode` in `src/Platforms/Android/AndroidManifest.xml`. Never reuse or lower a versionCode, or F-Droid/IzzyOnDroid won't ship the update ([#6](https://github.com/lochidev/Expandroid/issues/6)).

## Run it on an emulator

Use an x86_64 Google APIs image of the API level the app targets. If Visual Studio's SDK manager doesn't list it yet, Google's own `sdkmanager` does:

```powershell
$sdk = "C:\Program Files (x86)\Android\android-sdk"   # needs an Administrator shell under Program Files
& "$sdk\cmdline-tools\latest\bin\sdkmanager.bat" "emulator" "system-images;android-37.0;google_apis_playstore;x86_64"
& "$sdk\cmdline-tools\latest\bin\avdmanager.bat" create avd -n api37 -k "system-images;android-37.0;google_apis_playstore;x86_64" -d pixel_7
```

Turn the service on without tapping through Settings (debug or test devices only):

```powershell
adb shell settings put secure enabled_accessibility_services "com.dingleinc.texttoolspro/<service class>"
adb shell settings put secure accessibility_enabled 1
```

Find `<service class>` with `adb shell dumpsys package com.dingleinc.texttoolspro | findstr ExpanderAccessibilityservice`.

## Tests

The `tests/` folder is on the `test/suite` branch (pending review).

- **Unit tests** (`tests/Expandroid.Tests`, MSTest) cover the platform-independent code in `src/Models`: date-format conversion, locale dates and YAML/JSON handling.
  ```powershell
  dotnet test tests/Expandroid.Tests
  ```
- **Emulator tests** (`tests/emulator`) boot an AVD, install Expandroid plus a tiny test-host app, turn the service on and import a config through the Tasker broadcast. They then type with `adb shell input text` and check the result.
  ```powershell
  pwsh tests/emulator/run-emulator-tests.ps1 -Avd api37
  ```
  They need only the Android SDK and the .NET SDK. The exit code is the number of failed tests.

Add a test for any engine change. A unit test is enough if the logic can live in `src/Models`; otherwise add an emulator case in `run-emulator-tests.ps1` with a matching rule in `tests/emulator/test-config.yml`.

## Conventions

- Keep the engine (`ExpanderAccessibilityService.cs`, `ConfigImportReceiver.cs`, `src/Models`) changes small and focused. Explain the *why* in a comment that names the issue (`// Issue #61: ...`).
- Never make a field unreadable for espanso: new `Match` / `Params` properties should either be real espanso keys (serialised in snake_case by YamlDotNet) or be marked `[YamlIgnore]`.
- Don't modify `Match` objects in place unless you mean to change live rules. The UI and the service share them.
- One issue per branch and pull request, named after the issue (for example `fix/issue-61-cursor-marker`).
- Please build before opening a PR; the repository has no CI yet.

## Translations

Store texts are in `fastlane/metadata/android/<locale>/`. In-app strings are in `src/Pages/Index.razor` and `src/Platforms/Android/Resources/values/strings.xml`. See [#59](https://github.com/lochidev/Expandroid/issues/59).
