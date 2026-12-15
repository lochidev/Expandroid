# Expandroid

**An espanso-compatible text expander for Android.** Type a short trigger such as `:date` in almost any app and Expandroid replaces it with your text, the current date, a random choice, your clipboard or the result of a small form. You can import your existing [espanso](https://espanso.org) `.yml` config, so the same snippets work on your PC and your phone.

<p align="center">
    <a href="https://github.com/lochidev/Expandroid/issues">Report a bug</a>
    ·
    <a href="https://github.com/lochidev/Expandroid/issues">Request a feature</a>
    ·
    <a href="https://github.com/lochidev/Expandroid/releases">Releases</a>
    ·
    <a href="https://github.com/lochidev/Expandroid/blob/main/examples/config.yml">Example config</a>
    ·
    <a href="https://espanso.org/docs/get-started/">espanso docs</a>
</p>

<p align="center">
    <a href="https://apt.izzysoft.de/fdroid/index/apk/com.dingleinc.texttoolspro"><img src="https://gitlab.com/IzzyOnDroid/repo/-/raw/master/assets/IzzyOnDroid.png" alt="Get it on IzzyOnDroid" height="80"></a>
    <a href="https://play.google.com/store/apps/details?id=com.dingleinc.texttoolspro"><img src="https://cdn.rawgit.com/steverichey/google-play-badge-svg/master/img/en_get.svg" alt="Get it on Google Play" height="80"></a>
    <a href="https://github.com/lochidev/Expandroid/releases/latest"><img src="https://raw.githubusercontent.com/andOTP/andOTP/master/assets/badges/get-it-on-github.png" alt="Get it on GitHub" height="80"></a>
</p>

- Free and open source, with no internet permission: your snippets never leave the phone.
- Unlimited expansions.
- Reads and writes espanso YAML: `trigger`, `replace`, `vars` (date, echo, random, clipboard), `global_vars`, `word`, forms (text, multi-line, choice, list) and the `$|$` cursor marker.
- Can be kept in sync with your desktop config automatically through Tasker (see [Automation](docs/USER_GUIDE.md#automation-tasker-macrodroid)).

## Quick start

1. Install the app. On GitHub releases pick **arm64-v8a** for almost every phone made in the last few years. Use armeabi-v7a only for old 32-bit devices.
2. Open Expandroid and tap **Consent And Open Settings**. Find *Expandroid* under *Accessibility* and turn it on.
   - Android 13+ with an APK from outside Play may grey the switch out. Open *Settings → Apps → Expandroid*, use the **⋮** menu → **Allow restricted settings**, and try again.
3. Reopen Expandroid. Type a trigger in **Key**, its text in **Value**, tap **Add**, then **Make sure to save!**.
4. Type the trigger in another app. The built-in example `t:omw` becomes `On my way`.

To bring in an espanso file, use **Import → Proceed → Yml** and pick the file, then **Make sure to save!**. Try [examples/config.yml](examples/config.yml) first.

## Documentation

| | |
|---|---|
| [User guide](docs/USER_GUIDE.md) | Every feature, the supported espanso subset, date formats, forms, automation, and troubleshooting |
| [Architecture](docs/ARCHITECTURE.md) | How the accessibility service finds and replaces triggers, where data is stored, and the component map |
| [Contributing](CONTRIBUTING.md) | Building, running tests (unit and emulator), and project conventions |

## Good to know

- **Save your work.** Rules you add or import work straight away, but they are only written to storage when you tap **Make sure to save!**. Export a backup now and then.
- **Some apps can't be expanded.** Expandroid reads text through Android's accessibility API. Apps that draw their own text editors (some browsers' address bars, Google Docs, some note apps) don't report what you type. See [Troubleshooting](docs/USER_GUIDE.md#troubleshooting).
- **Only part of espanso is supported.** Shell, script, regex and match-file features are not available on Android. See [What is supported](docs/USER_GUIDE.md#what-is-supported).

# Announcements
Update: 7/18/2025

I've decided that I will only update the app once every 6 months. This is due to increased workload from my studies. I believe this app is now feature complete and has achieved it's original goals. What we have achieved so far,
- Free and open source forever.
- Provides unlimited unrestricted expansions.
- Supports most of essential espanso features including forms.
- Uses no internet permissions.
- Provides a way to keep your config files in sync with desktop espanso program. See <a href="https://github.com/lochidev/Expandroid/issues/55">#55</a>

The app will surely receive updates for all major android releases. Thank you for using the app and all the stars :D

# Build

See [CONTRIBUTING.md](CONTRIBUTING.md). In short: install Visual Studio with the .NET MAUI workload (or the .NET SDK plus `dotnet workload install maui-android`), then

```
dotnet build src/Expandroid.csproj -f <the android target in src/Expandroid.csproj>
```

Publishing APKs from the command line: https://learn.microsoft.com/en-us/dotnet/maui/android/deployment/publish-cli

# Consider donating for work already done if you found this app useful! 💙
<a href="https://www.buymeacoffee.com/lochi" target="_blank"><img src="https://cdn.buymeacoffee.com/buttons/default-yellow.png" alt="Buy Me A Coffee" height="41" width="174"></a>

BTC - bc1q0tv7u3yngq3xpmwlu4gzv8rnez27pv3xcsk6t8

LTC - ltc1qjphn23kql69c0ul6qu88sdsf09qxceswt78yey
