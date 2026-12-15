# Expandroid user guide

This guide describes the app with every fix on `integration/all-fixes` merged, that is, the next release.

- [How expansion works](#how-expansion-works)
- [Managing rules in the app](#managing-rules-in-the-app)
- [What is supported](#what-is-supported)
- [Variables](#variables)
- [Date formats](#date-formats)
- [The cursor marker `$|$`](#the-cursor-marker-)
- [Forms](#forms)
- [Importing and exporting](#importing-and-exporting)
- [Automation (Tasker, MacroDroid)](#automation-tasker-macrodroid)
- [Troubleshooting](#troubleshooting)
- [Privacy and permissions](#privacy-and-permissions)

## How expansion works

Expandroid runs an Android **accessibility service**. Every time the text in an editable field changes, it:

1. splits the field's text into words on **spaces and line breaks**,
2. looks the **last word** up in your rules (exact, case-sensitive match),
3. if it finds a rule, replaces that word with the rule's text and writes the whole field back.

Some consequences of this:

- **Triggers are single words.** A trigger containing a space (`they are`) can never match ([#14](https://github.com/lochidev/Expandroid/issues/14)).
- **Matching is case-sensitive.** `wk` and `Wk` are different triggers ([#8](https://github.com/lochidev/Expandroid/issues/8), [#67](https://github.com/lochidev/Expandroid/issues/67)).
- **Only the word you just typed expands.** Text you paste or that is already in the field is not touched ([#22](https://github.com/lochidev/Expandroid/issues/22)).
- **Typing in the middle of text:** the word just before the caret expands, and the caret stays after the inserted text ([#38](https://github.com/lochidev/Expandroid/issues/38)).
- **Triggers expand immediately** by default, as soon as the last word equals the trigger. Turn on **Word** to wait for a space or line break after the trigger. That also stops it firing when it is only the start of a longer word.
- **Undo:** press backspace once right after an expansion to get the typed trigger back.
- Commas *inside* a trigger (`,,t`) are fine ([#19](https://github.com/lochidev/Expandroid/issues/19)).

If an app stops reporting text changes, a fallback watcher checks the focused text field about once a second and expands from there ([#16](https://github.com/lochidev/Expandroid/issues/16), 7.3.x and later). It works in more apps, but it reacts more slowly.

## Managing rules in the app

On the **Text Expander** tab:

| Control | What it does |
|---|---|
| **Key** / **Value** | Trigger and replacement. Type `\n` in Value for a line break. |
| **Add** | Adds or updates the rule with this trigger. It is live straight away. |
| **Make sure to save!** | Writes all rules to storage. **Without this, changes are lost when the app or phone restarts.** |
| **Import / Export** | Read or write a `.yml` (espanso) or `.json` file. See below. |
| **Force Quit App** | Stops the app and its service. Reopen the app to start again. |
| **Variables** chip | Variables attached to the rule being edited. Delete removes one. |
| **Word** | Only expand when the trigger is followed by a space or line break. |
| **Templates** | One-tap variables: today, yesterday, tomorrow, time now, cursor marker. |
| **Advanced options for espanso users** | Build any variable by name, type and params (format, echo, offset). |
| **Edit** on a rule | Loads it into the editor. Change it and tap **Add** again. |
| **Delete** on a rule | Removes it (save afterwards). |

Each rule has an **On/Off** switch, so you can keep a rule without it expanding (#62). The editor has **Left word / Right word** options (#69) and an auto-growing **Value** box (#31). The list has an **A–Z** sort switch (#70), and the **About** tab shows the version number (#11).

The **Tools** tab is a separate text utility. It compares two texts, checks whether one contains something, replaces text, changes case, and adds Discord/Markdown formatting.

## What is supported

| espanso feature | Expandroid |
|---|---|
| `trigger`, `replace` | ✔ (single-word triggers) |
| `triggers:` (list), `regex:` | ✘. A `regex` match has no `trigger` and makes the import fail ([#55](https://github.com/lochidev/Expandroid/issues/55)). Keep regex matches in a separate file. |
| `word: true` | ✔ (space or line break on both sides) |
| `left_word`, `right_word` | ✔ ([#69](https://github.com/lochidev/Expandroid/issues/69)) |
| `propagate_case` | ✘ ([#67](https://github.com/lochidev/Expandroid/issues/67)) |
| `vars` of type `date`, `echo`, `random`, `clipboard` | ✔ |
| `vars` of type `shell`, `script`, `match`, `choice` (as var), `form` (as var) | ✘. With **Import** in the app, matches using them are skipped and counted. The Tasker import keeps them, and `{{name}}` then stays unexpanded. |
| `global_vars` | ✔ |
| `form`, `form_fields` (text, `multiline`, `choice`, `list`) | ✔ (form-only matches, see [Forms](#forms)) |
| `$|$` cursor marker | ✔ |
| several files, `imports:`, `filter_*`, `label`, `search_terms` | ✘ (one file; unknown keys are ignored) |
| A second `matches:` key in the same file | ✘ the import fails. When merging files, keep only the first `matches:` line ([#55](https://github.com/lochidev/Expandroid/issues/55)). |

## Variables

```yaml
matches:
  - trigger: ":greet"
    replace: "{{word}}, it is {{now}}"
    vars:
      - name: word
        type: random
        params:
          choices: ["Hi", "Hello", "Hey"]
      - name: now
        type: date
        params:
          format: "%H:%M"
```

- **echo**: fixed text from `params.echo`.
- **random**: one of `params.choices`.
- **date**: the current date/time in `params.format`, shifted by `params.offset` **seconds** (`-86400` = yesterday).
- **clipboard**: the clipboard text. Android 10+ only lets the app in front read the clipboard, so Expandroid briefly shows a small overlay to read it.
- **global_vars** work the same way but are available to every rule.

## Date formats

You can write formats in espanso's strftime style or in .NET's custom format style. Supported strftime codes are converted when the file is imported:

| Code | Meaning | Code | Meaning |
|---|---|---|---|
| `%Y` | 2024 | `%H` | 15 (24 h) |
| `%m` | 08 | `%I` | 03 (12 h) |
| `%d` | 05 | `%p` | PM |
| `%e` | 5 | `%M` | minutes |
| `%b` / `%h` | Aug | `%S` | seconds |
| `%B` | August | `%R` | `%H:%M` |
| `%a` | Sat | `%T` | `%H:%M:%S` |
| `%A` | Saturday | `%r` | `%I:%M:%S %p` |
| `%D` | `%m/%d/%Y` | `%F` | `%Y/%m/%d` (note `/`) |
| `%j`, `%w`, `%u` | day of year / week; **fixed at import time** | | |

Anything else is passed to .NET [`DateTime.ToString`](https://learn.microsoft.com/dotnet/standard/base-types/custom-date-and-time-format-strings), so `dd.MM.yyyy` or `yyyy-MM-dd` work directly.

**Language of month and day names.** They follow the phone's language. On a German phone `MMM` gives `Aug.` with a dot ([#27](https://github.com/lochidev/Expandroid/issues/27)). Set espanso's `locale:` param (for example `locale: en-US`) to fix the language, and use `%x` / `%X` for the locale's own date and time layout ([#63](https://github.com/lochidev/Expandroid/issues/63)).

**Exporting keeps date formats intact.** Older versions exported `dd` as `%%e` and could store the corrupted formats when you saved after an export ([#50](https://github.com/lochidev/Expandroid/issues/50)).

## The cursor marker `$|$`

Put `$|$` where the caret should go:

```yaml
  - trigger: ":frac"
    replace: '\frac{$|$}{}'
```

After the expansion, the three characters `$|$` are **selected**, so the next key you type replaces them. In browsers the selection can arrive late ([#17](https://github.com/lochidev/Expandroid/issues/17)).

`$|$` is only selected right after Expandroid inserted it, so a field that already contains `$|$` (for example an espanso file you are editing) is left alone ([#61](https://github.com/lochidev/Expandroid/issues/61)).

## Forms

Form matches open a small floating window over the current app:

```yaml
  - trigger: ":bday"
    form: |
      Hey [[name]],
      [[text]]
      Happy Birthday!
    form_fields:
      text:
        multiline: true
  - trigger: ":pick"
    form: "[[choices]]"
    form_fields:
      choices:
        type: choice        # or: list
        values: ["First", "Second"]
```

Fill in the fields and press **Submit**. The trigger is replaced with the form text, with each `[[field]]` filled in. The window can be dragged, and the **×** closes it without expanding. Put a space or `|` around each `[[field]]` so it is recognised. Forms can only be created by importing a config, not in the editor.

## Importing and exporting

- **Import (in the app)** adds the file's rules to your current ones. A rule with the same trigger is replaced. Global variables are *appended*, so importing the same file twice duplicates them. Matches with unsupported variable types are skipped and counted. Tap **Make sure to save!** afterwards.
- **Export** writes `ttconfig.yml` (espanso format) or `ttconfig.json` (Expandroid's own format, keeps everything) to a folder you pick.
- Rules are stored as JSON in the app's private storage (`keywords.json`, `global.json`). They are not shared with other apps and survive app updates.

## Automation (Tasker, MacroDroid)

Expandroid has a broadcast receiver, so another app can replace your whole rule set without any taps. This is useful for syncing with your desktop espanso file ([#55](https://github.com/lochidev/Expandroid/issues/55)).

**Tasker → System → Send Intent:**

| Field | Value |
|---|---|
| Action | `com.dingleinc.texttoolspro.IMPORT_CONFIG` |
| Extra | `config_string:%yaml` (the **contents** of the YAML file, not its path) |
| Package | `com.dingleinc.texttoolspro` |
| Class | `com.dingleinc.texttoolspro.ConfigImportReceiver` |
| Target | Broadcast Receiver |

For example, read the synced file into `%yaml` with *File → Read File*, then send the intent.

- You can set a secret code under *Automation (Tasker / MacroDroid)* in the app. Add it to the intent as a second extra, `token:<your code>`. Once a code is set, imports without it are rejected. Android 14+ senders that identify themselves are accepted if they are Tasker or MacroDroid. With no code set, nothing changes.
- **Everything is replaced and saved**, global variables included. Rules you only created on the phone are lost, so keep the desktop file as the source of truth.
- Expandroid answers with the broadcast `com.dingleinc.texttoolspro.CONFIG_RESULT`. Its `status` extra is `0` on success or an error message. Nothing is sent when `config_string` is empty.
- On 7.3.0 and 7.3.1, imported rules only apply after a restart or after turning the service off and on. [#71](https://github.com/lochidev/Expandroid/pull/71), merged on `main`, makes them apply immediately from the next release.
- Android limits an intent to about 1 MB. Very large configs may need splitting.
- From a computer: `adb shell am broadcast -a com.dingleinc.texttoolspro.IMPORT_CONFIG -n com.dingleinc.texttoolspro/com.dingleinc.texttoolspro.ConfigImportReceiver --es config_string "$(cat file.yml)"`, run inside `adb shell`. `tests/emulator/run-emulator-tests.ps1` shows a complete working example.

## Troubleshooting

**Nothing expands anywhere**
- Open Expandroid. If it asks for consent, the service is off: turn it on under *Accessibility*.
- On Samsung One UI, turn off *Put app to sleep* / battery optimisation for Expandroid. Versions before 7.3.1 crashed when One UI hibernated the app, and stayed broken while Settings still showed the service as *On* ([#68](https://github.com/lochidev/Expandroid/issues/68)).
- MIUI and some other ROMs turn accessibility services off on their own ([#1](https://github.com/lochidev/Expandroid/issues/1), [#39](https://github.com/lochidev/Expandroid/issues/39), [#34](https://github.com/lochidev/Expandroid/issues/34)). Turning the service off and on again usually helps.
- The service switch is greyed out (Android 13+, APK installed from outside Google Play): open *Settings → Apps → Expandroid*, tap **⋮** → **Allow restricted settings**, then turn the service on again ([#49](https://github.com/lochidev/Expandroid/issues/49)).

**Works in some apps but not others**
- Force-stop the other app and open it again. Apps that were already open before the service started sometimes don't report their text until restarted ([#60](https://github.com/lochidev/Expandroid/issues/60)).
- Fields that are not standard Android text boxes, such as some browser address bars, Google Docs or Samsung Notes, may not report text at all ([#16](https://github.com/lochidev/Expandroid/issues/16), [#37](https://github.com/lochidev/Expandroid/issues/37)). A floating note app is a workaround: type there, then copy.
- Chromebooks: not confirmed to work ([#65](https://github.com/lochidev/Expandroid/issues/65)).

**The cursor jumps or blank lines disappear after an expansion** ([#50](https://github.com/lochidev/Expandroid/issues/50), [#38](https://github.com/lochidev/Expandroid/issues/38))
Expandroid replaces the whole field's text, and some editors (rich-text and Markdown apps) reformat it. Ending the replacement with `$|$` keeps the caret at the end of the inserted text. Expandroid also puts the caret back after the inserted text when the editor moves it to the start (verified in Notesnook; Obsidian still moves it after multi-line replacements).

**Unsaved rule changes after the service restarts**
Android sometimes restarts the accessibility service (when it is switched off and on, or its process restarts). The app now hands its rules, including unsaved edits, to the restarted service while it is open. Rules are only kept after the app closes once you tap **Make sure to save!**.

**An expansion that is undone by itself, or a form that opens again after Submit**
Some rich-text editors (Notesnook) drop a trailing line break right after an expansion. Older versions took that for a backspace and undid the expansion. Expandroid now ignores it for a moment after its own change, and a real backspace still undoes.

**An import fails**
Check for `regex:` matches, a second `matches:` key, tabs instead of spaces, or invalid YAML. Import [examples/config.yml](../examples/config.yml) to confirm the importer itself works, then add your matches in chunks.

**APK says "not compatible"**
Download the arm64-v8a APK. Pixels and other 64-bit-only phones can't install armeabi-v7a ([#53](https://github.com/lochidev/Expandroid/issues/53)).

When you report a bug, include the app version (*Settings → Apps → Expandroid*), the Android version and phone model, the app you were typing in, and ideally the exported config.

## Privacy and permissions

- **Accessibility service:** needed to read what you type in text fields and replace triggers. Nothing is sent anywhere, and the app has no internet permission.
- **Storage:** only used on old Android versions for import/export. Newer versions use the system file picker.
- **Overlay windows:** forms and the clipboard workaround draw a small window through the accessibility service.
