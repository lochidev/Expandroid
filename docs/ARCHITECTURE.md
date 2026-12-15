# Architecture

Expandroid is a .NET MAUI app with a Blazor (MudBlazor) UI. The text-expansion engine is a native Android `AccessibilityService` written in C#. The UI, the service and the import receiver all run **in the same process** and talk through `CommunityToolkit.Mvvm`'s `WeakReferenceMessenger`.

A flow chart of the service, with the issue each step fixes, is in [`Expandroid Core Architecture & Flow.svg`](Expandroid%20Core%20Architecture%20%26%20Flow.svg). It is plain SVG: edit it directly.

## Map of the code

| File | Role |
|---|---|
| `src/Pages/Index.razor` | The whole UI: rule editor and list, import/export, templates, Tools tab. Owns the in-memory `Dictionary<string, Match>` the user edits, and saves it. |
| `src/Platforms/Android/Services/ExpanderAccessibilityService.cs` | The engine (`ExpanderAccessibilityservice`). Receives accessibility events, finds triggers, expands variables, shows form overlays and writes text back. |
| `src/Platforms/Android/ConfigImportReceiver.cs` | Exported `BroadcastReceiver` for `com.dingleinc.texttoolspro.IMPORT_CONFIG` (Tasker/MacroDroid). Parses YAML, overwrites `keywords.json` / `global.json` and tells the service to reload. |
| `src/Platforms/Android/Services/CheckIfActivated.cs` | Is the service enabled? Opens accessibility settings and asks for the storage permission. Behind `ICheckIfActivated`. |
| `src/Models/DictWrapper.cs` | Config model: `DictWrapper` (`matches`, `global_vars`), `Match`, `Var`, `Params`, `FormOption`. |
| `src/Models/Utils.cs` | strftime ⇄ .NET date-format conversion. |
| `src/Models/AppSettings.cs` | Supported var types and storage paths. |
| `src/Models/AcServiceMessage.cs`, `AcGlobalsMessage.cs` | Messenger payloads. |
| `src/Platforms/Android/Resources/xml/accessibility_service.xml` | Service config: listens to `typeViewTextChanged`, `typeViewFocused`, `typeViewClicked`, can read window content, 100 ms notification timeout. |
| `src/Platforms/Android/Resources/Layout/floatview.xml` | The draggable overlay used by forms and by the clipboard workaround. |

## Storage

| Path | Content | Written by |
|---|---|---|
| `AppDataDirectory/keywords.json` | `Dictionary<trigger, Match>` (System.Text.Json, property names as in C#) | **Make sure to save!**, Tasker import |
| `AppDataDirectory/global.json` | `List<Var>` global variables | any import |
| `CacheDirectory/keywords.json` | pre-6.x location, migrated on first start | – |

The YAML side uses YamlDotNet with `UnderscoredNamingConvention`, so `Form_Fields` ⇄ `form_fields`, `Global_vars` ⇄ `global_vars`, and unknown keys are ignored.

## Messages

`AcServiceMessage` carries `(string command, Match match)`:

| Command | Sent by | Service reaction |
|---|---|---|
| `"Add"` | UI on add/edit/import/startup | `dict[match.Trigger] = match` (if it has a replace or a form) |
| `"Remove"` | UI on delete | removes the trigger |
| `"Reset"` | Tasker receiver after writing files | reloads `keywords.json` and `global.json` (restored by #71) |
| `"Quit"` | Force Quit, consent flow | `DisableSelf()` |
| `"_"` | service on connect | the app answers by re-sending its rules (unsaved edits included) and global variables, because a re-created service only knows `keywords.json` |

`AcGlobalsMessage` replaces the service's global variables.

Because everything is in one process, the UI and the service often share the **same `Match` instances**. Changing a `Match` object in the UI changes what the service expands right away, and any code that modifies matches in place (for example to convert formats for export) also changes the live rules. Work on copies.

## The expansion pipeline

```
AccessibilityEvent
 └─ OnAccessibilityEvent
     ├─ source is an editable *EditText* → HandleTextExpansionAsync(event, node.Text)
     └─ otherwise → StartPackageWatcher(package)   (one per foreground package)

StartPackageWatcher  (Task.Run loop, ~1 s)
 └─ while the package is still in the foreground:
      find the focused editable EditText (FindFocus(Input), then DFS)
      if no native text event for > 1.5 s ("silent") and the text changed
          → HandleTextExpansionAsync(triggerEvent, text)
      else back off by up to 5 s

HandleTextExpansionAsync(event, fieldText)
 ├─ echo of our own last write → put the caret back after the inserted text (#50)
 ├─ CheckAndUpdateCursorArgs(fieldText, send: true)   select "$|$" only if we just inserted it (#61)
 ├─ token = word before the caret (#38), else the last word (split on " ", "\n", "\r\n", " ,")
 ├─ same text as last time → stop
 ├─ a form was just submitted → replace the form trigger with the form result
 ├─ editor dropped our trailing "\n" within 600 ms → accept it, not an undo
 ├─ text == last expansion minus its last char → undo: restore the typed text
 ├─ just closed a form → skip a couple of events
 └─ dict[token] found
      ├─ rule switched off → stop (#62)
      ├─ word / left_word / right_word → separators required on those sides (#69)
      ├─ form → build the overlay (EditText / Spinner / ListView per [[field]]), stop
      └─ expand global vars, then the match's vars (echo / random / clipboard / date)
         replace only the typed occurrence (#9, #38) → DoExpansion(event, newText)

DoExpansion
 ├─ node = event.Source, or the focused EditText from the active window
 ├─ ACTION_SET_TEXT with the whole new field text
 ├─ remember the written text for the editor's follow-up event (#50, #61)
 └─ refresh, then ACTION_SET_SELECTION at "$|$" (selected) or after the inserted text
```

State kept between events: `previousOriginal` and `previousExpansion` (de-duplication and undo), `formExpansion` and `formKey` (form result to insert), and `skipNextFormEvent`.

### Clipboard on Android 10+

Only the foreground app may read the clipboard. For `clipboard` vars, the service briefly adds the overlay window (`ShowTemporaryForm`), reads `Clipboard.Default`, then removes it (#35).

## Things to know before changing the engine

These are behaviours of 7.3.x that are easy to trip over. On `integration/all-fixes`, every item that names a fix branch is fixed.

- **Trigger position.** `triggerIndex` uses `IndexOf`, the *first* occurrence of the token in the field. If the same letters occur earlier, the replacement starts there and replaces every later occurrence, and `word` checks inspect the wrong characters (fix in `fix/issue-69-word-boundaries`).
- **The `$|$` selection runs on every event**, not only after an expansion (#61, fix in `fix/issue-61-cursor-marker`).
- **Export converts date formats on the live objects**, and `Utils.GetOriginalFormat` corrupts `dd` into `%%e` because it replaces in a fixed order (#50, fix in `fix/issue-50-date-export-roundtrip`).
- **Dates use `CultureInfo.CurrentCulture`** (the phone's language), so month names and abbreviations differ by device (#27).
- `Match(Match og)` copies `Vars` with `[.. og.Vars]` and throws if `Vars` is null. `Var(Var og)` does the same for `Params`.
- `ConfigImportReceiver` builds its dictionary with `Add`, so a duplicate trigger fails the whole import. It also keeps matches with unsupported variable types, whereas the in-app import skips them.
- The receiver is exported with no permission, so any app on the device can replace the rules. The commented-out allow-list could not have worked: in `OnReceive`, `Binder.CallingUid` is Expandroid's own uid, not the sender's. `fix/tasker-import-auth` restores the list using Android 14's `SentFromPackage` (only set when the sender opts in) and adds an optional shared secret (`token` extra).
- The trigger is the last word of the whole field. The caret-based lookup that fixed #38 in 7.1.0 was lost in the 7.3 rewrite (`fix/issue-38-expand-before-caret` restores it).
- Exceptions inside the service are swallowed (`catch (Exception) { }`), so failures are silent. `adb logcat` shows the crash only when something escapes, as in #68.
- **The service can be re-created** by Android (switched off/on, process restart, an automation tool connecting). The old instance never unregisters from `WeakReferenceMessenger`, and the new one only loads `keywords.json`, so unsaved UI edits are lost to it (`fix/service-resync-after-rebind`: unregister in `OnDestroy`, and the page re-sends its rules when the service sends `_`).
- **Undo is detected by text only:** "field equals the last expansion minus one character". Editors that drop a trailing newline after `SET_TEXT` trigger it falsely (`fix/trailing-newline-false-undo` ignores that case for 600 ms after our own write).
- **Some editors reset the caret to 0 after `SET_TEXT`** (Notesnook). `fix/issue-50-caret-after-expansion` re-applies the selection on the editor's follow-up event.
- Edit in the UI only copies trigger, replace and vars into the editor. The `word` flag and forms are not carried over. On `integration/all-fixes`, `word`, `left_word`, `right_word` and the On/Off state are copied too. Forms still are not.

## Build targets

`src/Expandroid.csproj` targets one Android TFM (see `<TargetFrameworks>`). Release builds produce per-ABI APKs for `android-arm64` and `android-arm` with AOT. The `versionCode` lives both in the csproj (`ApplicationVersion`) and in `Platforms/Android/AndroidManifest.xml`. Keep them in step and always increase them: F-Droid/IzzyOnDroid ignore releases whose `versionCode` does not increase (#6).
