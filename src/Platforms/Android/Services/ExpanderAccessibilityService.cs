using Android;
using Android.AccessibilityServices;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Android.Views.Accessibility;
using Android.Widget;
using CommunityToolkit.Mvvm.Messaging;
using Expandroid.Models;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;

[Service(Exported = false, Label = "Expandroid", Permission = Manifest.Permission.BindAccessibilityService)]
[IntentFilter(["android.accessibilityservice.AccessibilityService"])]
[MetaData("android.accessibilityservice", Resource = "@xml/accessibility_service")]
public class ExpanderAccessibilityservice : AccessibilityService, Android.Views.View.IOnTouchListener
{
    private Dictionary<string, Match> dict;
    private List<Var> globals;
    private readonly Bundle CursorArgs = new();
    private readonly Bundle TextArgs = new();
    private const string CursorStr = "$|$";
    private WindowManagerLayoutParams layoutParams;
    private Android.Views.View floatView;
    private IWindowManager windowManager;
    private static readonly string[] _separators = [" ", "\n", "\r\n", " ,"];
    private static readonly string[] _formSeparators = [" ", "|", "\r\n", "\n"];
    private static readonly string[] _lineSeparators = ["\r\n", "\n"];
    private float xDown, yDown;
    private LinearLayout rowContainer;
    private string previousOriginal = "";
    private string previousExpansion = "";
    // When previousExpansion was written, to tell an editor's own clean-up from a user backspace.
    private DateTime _previousExpansionAt = DateTime.MinValue;
    private const int EditorNormaliseWindowMs = 600;
    private string formExpansion = "";
    private string formKey = "";
    private bool skipNextFormEvent = false;
    private int skipCount = 0;
    // Issue #61: "$|$" may legitimately appear in a field (for example while editing an espanso
    // .yml file). Only move the caret onto a marker when Expandroid itself just inserted one;
    // otherwise every edit would select the nearest "$|$" and the next keystroke would delete it.
    private const double CursorPendingWindowMs = 3000;
    private DateTime _cursorPendingUntil = DateTime.MinValue;
    // Issue #38: caret position to restore after an expansion made in the middle of the text
    // (-1 = default behaviour: caret at the "$|$" marker or at the end).
    private int _caretAfterExpansion = -1;
    // The exact field text Expandroid wrote. The early caret move is only allowed while the field
    // still shows exactly that text (the late-applied SetText case); once the user has typed
    // anything, a "$|$" in the field is just text.
    private string _cursorPendingText = null;
    // Issue #50: some editors (web views / rich-text, e.g. Notesnook) apply ACTION_SET_TEXT late and
    // put the caret back at position 0, so the next keystroke lands at the start of the field.
    // After an expansion we remember the text we wrote and where the caret belongs, and place the
    // caret once more on the follow-up event if the field still shows exactly that text.
    private const double CaretRetryWindowMs = 3000;
    private string _caretRetryText = null;
    private int _caretRetryPos = -1;
    private DateTime _caretRetryUntil = DateTime.MinValue;

    public override void OnCreate()
    {
        base.OnCreate();
        dict = [];
        WeakReferenceMessenger.Default.Register<AcServiceMessage>(this, (r, m) =>
        {
            string cmd = m.Value.Item1;
            Match item = m.Value.Item2;
            if (cmd == "Add")
            {
                if (!string.IsNullOrEmpty(item.Form) || !(string.IsNullOrEmpty(item.Trigger) || string.IsNullOrEmpty(item.Replace)))
                {
                    //dict.AddOrUpdate(item.Trigger, item,
                    //(key, oldValue) => item);
                    dict[item.Trigger] = item;
                }
            }
            else if (cmd == "Quit")
            {
                DisableSelf();
            }
            else if (cmd == "Reset")
            {
                ImportConfigFromFile();
            }
            else if (cmd is not "_" && item?.Trigger is not null)
            {
                _ = dict.Remove(item.Trigger, out _);
            }
        });
        WeakReferenceMessenger.Default.Register<AcGlobalsMessage>(this, (r, m) =>
        {
            globals = m.Value;
        });
        ImportConfigFromFile();
    }

    private void ImportConfigFromFile()
    {
        try
        {
            if (File.Exists(AppSettings.DictPath))
            {
                using FileStream stream = File.OpenRead(AppSettings.DictPath);
                dict = JsonSerializer.Deserialize<Dictionary<string, Match>>(stream);
            }
            else
            {
                dict = [];
            }

            if (File.Exists(AppSettings.GlobalVarsPath))
            {
                using FileStream stream = File.OpenRead(AppSettings.GlobalVarsPath);
                globals = JsonSerializer.Deserialize<List<Var>>(stream);
            }
        }
        catch (Exception)
        {
        }
    }

    private readonly ConcurrentDictionary<string, CancellationTokenSource> _packageWatchers = new();
    private readonly ConcurrentDictionary<string, string> _lastKnownText = new();
    private readonly ConcurrentDictionary<string, DateTime> _lastEventTimes = new();

    // Threshold before the watcher takes over (in milliseconds)
    private const double SilentThresholdMs = 1500;
    private void ShowTemporaryForm()
    {
        windowManager.AddView(floatView, layoutParams);
    }

    private void RemoveTemporaryForm()
    {
        windowManager.RemoveView(floatView);
        rowContainer.RemoveAllViewsInLayout();
    }
    public override async void OnAccessibilityEvent(AccessibilityEvent e)
    {
        try
        {
            if (e == null)
            {
                return;
            }

            string packageName = e.PackageName?.ToString();

            if (string.IsNullOrEmpty(packageName))
            {
                return;
            }

            bool isRelevantTextEvent = false;

            // --------------------------------------------------
            // CHECK EVENT SOURCE FOR EDITTEXT
            // --------------------------------------------------
            using (AccessibilityNodeInfo node = e.Source)
            {
                if (node != null)
                {
                    string className = node.ClassName?.ToString();

                    bool isEditText =
                        !string.IsNullOrEmpty(className) &&
                        className.Contains("EditText") &&
                        node.Editable;

                    isRelevantTextEvent = isEditText;
                    if (isEditText)
                    {
                        _lastEventTimes[packageName] = DateTime.UtcNow;
                        string expansionStr = node.Text?.ToString();
                        if (!string.IsNullOrWhiteSpace(expansionStr))
                        {
                            await HandleTextExpansionAsync(e, expansionStr);
                        }

                        // If handled natively, we return. Watcher stays alive but sleeps.
                        // Update timestamp because this was a verified typing event.
                        return;
                    }
                }
            }

            // Catch other text-centric native events (like text changes or focus shifts inside text fields)
            if (e.EventType == EventTypes.ViewTextChanged ||
                e.EventType == EventTypes.ViewTextTraversedAtMovementGranularity ||
                e.EventType == EventTypes.ViewFocused)
            {
                isRelevantTextEvent = true;
            }

            if (isRelevantTextEvent)
            {
                _lastEventTimes[packageName] = DateTime.UtcNow;
            }

            // --------------------------------------------------
            // FALLBACK WATCHER BOOTSTRAP
            // --------------------------------------------------
            StartPackageWatcher(packageName, e);
        }
        catch (Exception)
        {

        }
    }

    private void StartPackageWatcher(string packageName, AccessibilityEvent triggerEvent)
    {
        if (_packageWatchers.ContainsKey(packageName))
        {
            return;
        }

        var cts = new CancellationTokenSource();

        if (!_packageWatchers.TryAdd(packageName, cts))
        {
            return;
        }

        CancellationToken token = cts.Token;
        const int watcherDelayMs = 1000;
        int additionalDelayMs = 1000;
        const int maxAdditionalDelayMs = 5000;

        _ = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    AccessibilityNodeInfo root = RootInActiveWindow;

                    if (root == null)
                    {
                        await Task.Delay(watcherDelayMs, token);
                        continue;
                    }

                    try
                    {
                        // --------------------------------------------
                        // CHECK IF THIS APP IS STILL FOREGROUND
                        // --------------------------------------------
                        string currentPackage = root.PackageName?.ToString();

                        if (currentPackage != packageName)
                        {
                            break;
                        }

                        // --------------------------------------------
                        // TIMEOUT LOGIC & FIND CURRENTLY FOCUSED EDITTEXT
                        // --------------------------------------------
                        using (AccessibilityNodeInfo focusedNode = FindFocusedEditText(root))
                        {
                            if (focusedNode != null)
                            {
                                string text = focusedNode.Text?.ToString() ?? "";

                                // Calculate time since the last native AccessibilityEvent
                                DateTime lastEventTime = _lastEventTimes.TryGetValue(packageName, out DateTime time) ? time : DateTime.MinValue;
                                bool isSilent = (DateTime.UtcNow - lastEventTime).TotalMilliseconds > SilentThresholdMs;

                                if (isSilent)
                                {
                                    // FALLBACK TRIGGERED: App stopped sending native events
                                    additionalDelayMs = 1000; // Reset additional delay
                                    if (!string.IsNullOrWhiteSpace(text))
                                    {
                                        bool changed = !_lastKnownText.TryGetValue(packageName, out string last) || last != text;

                                        if (changed)
                                        {
                                            _lastKnownText[packageName] = text;
                                            await HandleTextExpansionAsync(triggerEvent, text);
                                        }
                                    }
                                    else
                                    {
                                        _lastKnownText[packageName] = "";
                                    }
                                }
                                else
                                {
                                    // NATIVE IS WORKING: Just sync state so we don't accidentally fire
                                    // old text if the app suddenly goes silent.
                                    _lastKnownText[packageName] = text;
                                    // Additional delay
                                    await Task.Delay(additionalDelayMs, token);
                                    if (additionalDelayMs < maxAdditionalDelayMs)
                                    {
                                        additionalDelayMs += 1000;
                                    }
                                }
                            }
                        }
                    }
                    finally
                    {
                        root.Dispose();
                    }

                    await Task.Delay(watcherDelayMs, token);
                }
            }
            catch (Android.OS.OperationCanceledException)
            {
            }
            catch (Exception)
            {
            }
            finally
            {
                _ = _packageWatchers.TryRemove(packageName, out _);
                _ = _lastKnownText.TryRemove(packageName, out _);
                _ = _lastEventTimes.TryRemove(packageName, out _); // Cleanup memory
            }
        }, token);
    }

    private AccessibilityNodeInfo FindFocusedEditText(AccessibilityNodeInfo root)
    {
        if (root == null)
            return null;

        try
        {
            // 1. Best case: ask Android directly for the input-focused node.
            AccessibilityNodeInfo focused = root.FindFocus(NodeFocus.Input);

            if (focused != null)
            {
                string className = focused.ClassName?.ToString();

                bool isEditText =
                    !string.IsNullOrEmpty(className) &&
                    className.Contains("EditText") &&
                    focused.Editable;

                if (isEditText)
                {
                    return focused;
                }

                focused.Dispose();
            }

            // 2. Fallback: iterative DFS through the accessibility tree.
            var stack = new Stack<AccessibilityNodeInfo>();
            stack.Push(root);

            while (stack.Count > 0)
            {
                AccessibilityNodeInfo node = stack.Pop();

                try
                {
                    string className = node.ClassName?.ToString();

                    bool isEditText =
                        !string.IsNullOrEmpty(className) &&
                        className.Contains("EditText") &&
                        node.Editable;

                    bool isFocused =
                        node.Focused ||
                        node.AccessibilityFocused;

                    if (isEditText && isFocused)
                    {
                        return node;
                    }

                    // Reverse push order so the first child is examined first.
                    for (int i = node.ChildCount - 1; i >= 0; i--)
                    {
                        AccessibilityNodeInfo child = node.GetChild(i);

                        if (child != null)
                        {
                            stack.Push(child);
                        }
                    }
                }
                catch
                {
                    // Ignore inaccessible/broken nodes.
                }

                if (node != root)
                {
                    node.Dispose();
                }
            }
        }
        catch
        {
            // Ignore failures caused by changing accessibility trees.
        }

        return null;
    }


    public async Task HandleTextExpansionAsync(AccessibilityEvent e, string expansionStr)
    {
        try
        {
            if (string.IsNullOrEmpty(expansionStr))
            {
                return;
            }
            // Issue #50: follow-up event for our own SetText -> put the caret back where it belongs.
            if (_caretRetryText is not null && expansionStr == _caretRetryText && DateTime.UtcNow <= _caretRetryUntil)
            {
                RetryCaret(e, _caretRetryPos);
                _caretRetryText = null;
            }

            string original = expansionStr; //not modified
            CheckAndUpdateCursorArgs(expansionStr, sendIfCursorFound: true, e);
            string[] arr = expansionStr.Split(_separators, StringSplitOptions.RemoveEmptyEntries);
            bool send = false;
            bool storeOriginal = true;
            string text = arr[^1];
            // Issue #38 (fixed in 7.1.0, lost in the 7.3 rewrite): when the caret is inside the
            // text, the trigger is the word just before the caret, not the last word of the field.
            int caret = GetCaretPosition(e);
            bool caretInside = caret > 0 && caret < expansionStr.Length;
            if (caretInside)
            {
                string[] beforeCaret = expansionStr[..caret].Split(_separators, StringSplitOptions.RemoveEmptyEntries);
                text = beforeCaret.Length > 0 ? beforeCaret[^1] : "";
            }
            _caretAfterExpansion = -1;
            if (previousOriginal == original)
            {
                return;
            }
            else if (formExpansion != "")
            {
                expansionStr = original.Replace(formKey, formExpansion);
                storeOriginal = true;
                send = true;
                formExpansion = "";
            }
            else if (previousExpansion.Length > 1 && previousExpansion.EndsWith('\n') && previousExpansion[..^1] == original &&
                (DateTime.UtcNow - _previousExpansionAt).TotalMilliseconds < EditorNormaliseWindowMs)
            {
                // Rich text editors (e.g. Notesnook) drop a trailing newline right after SetText.
                // That looks exactly like "backspace right after the expansion" (the undo below) and
                // used to put the trigger back, which re-opened forms ending in a newline. Accept the
                // editor's text instead; a real backspace later is compared against it and still undoes.
                previousExpansion = original;
                return;
            }
            else if (previousExpansion != "" && previousExpansion[..^1] == original)
            {
                expansionStr = previousOriginal;
                storeOriginal = false;
                send = true;
            }
            else if (skipNextFormEvent)
            {
                if (skipCount > 1)
                {
                    skipNextFormEvent = false;
                    skipCount = 0;
                }
                skipCount++;
                return;
            }
            else if (dict.TryGetValue(text, out Match match))
            {
                // Issue #62: rules can be switched off in the app without deleting them.
                if (!match.Enabled)
                {
                    return;
                }
                string replace = match.Replace;
                int triggerIndex = expansionStr.IndexOf(text);
                // Issue #69: "text" is the last token of the field, i.e. what the user just typed.
                // IndexOf finds the FIRST occurrence, which can sit inside an earlier word
                // ("mila" inside "assimila"): the replacement then started there and replaced
                // every later occurrence too, and word-boundary checks looked at the wrong spot.
                // The last occurrence is always the token being typed.
                triggerIndex = expansionStr.LastIndexOf(text);
                // Issue #38: typed in the middle -> the occurrence just before the caret.
                if (caretInside)
                {
                    triggerIndex = expansionStr[..caret].LastIndexOf(text);
                }
                // echo, random, clipboard and date only supported
                if (match.Word)
                {
                    //check the start
                    if (triggerIndex == 0)
                    {
                        if (!_separators.Contains(expansionStr[triggerIndex + text.Length].ToString()))
                        {
                            return;
                        }
                    }
                    //check the start and end
                    else if (!_separators.Contains(expansionStr[triggerIndex - 1].ToString()) || !_separators.Contains(expansionStr[triggerIndex + text.Length].ToString()))
                    {
                        return;
                    }
                }
                // Issue #69: espanso's one-sided word boundaries (left_word / right_word).
                // "word: true" already checks both sides above, so only run when it is off.
                if (!match.Word && (match.Left_Word || match.Right_Word))
                {
                    if (match.Left_Word && triggerIndex > 0 && !IsWordSeparator(expansionStr[triggerIndex - 1]))
                    {
                        return;
                    }
                    if (match.Right_Word)
                    {
                        int afterIndex = triggerIndex + text.Length;
                        if (afterIndex >= expansionStr.Length || !IsWordSeparator(expansionStr[afterIndex]))
                        {
                            return;
                        }
                    }
                }
                if (!string.IsNullOrEmpty(match.Form))
                {
                    string[] formLines = match.Form.Split(_lineSeparators, StringSplitOptions.RemoveEmptyEntries);
                    var replaceDict = new Dictionary<string, string>();
                    foreach (string line in formLines)
                    {
                        LinearLayout row = new(BaseContext)
                        {
                            Orientation = Orientation.Horizontal
                        };
                        if (line.Contains("[["))
                        {
                            string[] words = line.Split(_formSeparators, StringSplitOptions.RemoveEmptyEntries);
                            if (words.Length > 0)
                            {
                                foreach (string word in words)
                                {
                                    if (word.StartsWith("[["))
                                    {
                                        // we need to add a control after checking form_fields
                                        int endIndex = word.IndexOf(']');
                                        string placeholderStr = word[2..endIndex];
                                        FormOption formOption = null;
                                        if (match.Form_Fields is not null && match.Form_Fields.ContainsKey(placeholderStr))
                                        {
                                            formOption = match.Form_Fields[placeholderStr];
                                        }
                                        if (formOption?.Type == "choice")
                                        {
                                            var spinner = new Spinner(BaseContext);
                                            var adapter = new ArrayAdapter<string>(BaseContext, Android.Resource.Layout.SimpleSpinnerDropDownItem, formOption.Values);
                                            spinner.Adapter = adapter;
                                            spinner.ItemSelected += (sender, e) =>
                                            {
                                                replaceDict[placeholderStr] = formOption.Values[e.Position];
                                            };
                                            _ = row.Post(() => row.AddView(spinner));
                                        }
                                        else if (formOption?.Type == "list")
                                        {
                                            var listView = new Android.Widget.ListView(BaseContext);
                                            var adapter = new ArrayAdapter<string>(BaseContext, Android.Resource.Layout.SimpleListItem1, formOption.Values);
                                            listView.Adapter = adapter;
                                            listView.ItemClick += (sender, e) =>
                                            {
                                                replaceDict[placeholderStr] = formOption.Values[e.Position];
                                            };
                                            _ = row.Post(() => row.AddView(listView));
                                        }
                                        else
                                        {
                                            //add edittext widget
                                            _ = row.Post(() =>
                                            {
                                                var et = new EditText(BaseContext)
                                                {
                                                    Hint = placeholderStr
                                                };

                                                et.TextChanged += (sender, e) =>
                                                {
                                                    string text = e.Text.ToString();
                                                    if (!replaceDict.TryAdd(placeholderStr, text))
                                                    {
                                                        replaceDict[placeholderStr] = text;
                                                    }
                                                };
                                                row.AddView(et);
                                            });
                                        }
                                    }
                                    else
                                    {
                                        AddTextView(row, word);
                                    }
                                }
                            }
                        }
                        else
                        {
                            AddTextView(row, line);
                        }
                        _ = rowContainer.Post(() =>
                        {
                            rowContainer.AddView(row);
                        });
                    }
                    var submitButton = new Android.Widget.Button(BaseContext)
                    {
                        Text = "Submit",
                    };
                    submitButton.Click += (sender, ea) =>
                    {
                        // Replace all occurrences of keys with values
                        string formText = match.Form;
                        foreach (KeyValuePair<string, string> item in replaceDict)
                        {
                            string key = $"[[{item.Key}]]";
                            formText = formText.Replace(key, item.Value);
                        }
                        windowManager.RemoveView(floatView);
                        rowContainer.RemoveAllViewsInLayout();
                        formExpansion = formText;
                        formKey = text;
                    };
                    _ = rowContainer.Post(() =>
                    {
                        rowContainer.AddView(submitButton);
                    });
                    windowManager.AddView(floatView, layoutParams);
                }
                else
                {
                    if (globals is not null)
                    {
                        foreach (Var item in globals)
                        {
                            replace = await ParseItemAsync(item, replace);
                        }
                    }
                    if (match.Vars is not null && match.Vars.Count > 0)
                    {
                        foreach (Var item in match.Vars)
                        {
                            replace = await ParseItemAsync(item, replace);
                        }
                    }
                    if (replace is not null)
                    {
                        string end = expansionStr[triggerIndex..].Replace(text, replace);
                        expansionStr = expansionStr[..triggerIndex] + end;
                        // Issues #38 / #9: replace only the occurrence that was typed. The two lines
                        // above also replace every later occurrence of the trigger text, e.g. the
                        // same word again after the caret. (Here expansionStr was still == original.)
                        expansionStr = original[..triggerIndex] + replace + original[(triggerIndex + text.Length)..];
                        if (caretInside && !replace.Contains(CursorStr))
                        {
                            _caretAfterExpansion = triggerIndex + replace.Length;
                        }
                        send = true;
                    }
                }
            }
            if (send)
            {
                DoExpansion(e, expansionStr);
                if (storeOriginal)
                {
                    previousOriginal = original;
                    previousExpansion = expansionStr;
                    _previousExpansionAt = DateTime.UtcNow;
                }
                else
                {
                    previousOriginal = "";
                    previousExpansion = "";
                }
            }



        }
        catch (Exception)
        {

        }
    }

    private void DoExpansion(AccessibilityEvent e, string og)
    {
        AccessibilityNodeInfo node = e?.Source;
        AccessibilityNodeInfo root = null;

        try
        {
            // --------------------------------------------------
            // FALLBACK: if Source is null, scan full root tree
            // --------------------------------------------------
            if (node == null)
            {
                root = RootInActiveWindow;

                if (root == null)
                {
                    return;
                }

                node = FindFocusedEditText(root);
            }

            if (node == null)
            {
                return;
            }

            // --------------------------------------------------
            // SET TEXT
            // --------------------------------------------------
            TextArgs.Remove(AccessibilityNodeInfo.ActionArgumentSetTextCharsequence);
            TextArgs.PutCharSequence(
                AccessibilityNodeInfo.ActionArgumentSetTextCharsequence,
                og);

            _ = node.PerformAction(Android.Views.Accessibility.Action.SetText, TextArgs);

            // Issue #61: remember that we just inserted a caret marker, so the follow-up
            // text event (some apps apply SetText late) may still place the caret on it.
            if (og.Contains(CursorStr))
            {
                _cursorPendingUntil = DateTime.UtcNow.AddMilliseconds(CursorPendingWindowMs);
                _cursorPendingText = og;
            }
            // Issue #50: remember where the caret belongs (markers are handled by #61's path above).
            if (!og.Contains(CursorStr))
            {
                _caretRetryText = og;
                _caretRetryPos = _caretAfterExpansion >= 0 && _caretAfterExpansion <= og.Length ? _caretAfterExpansion : og.Length;
                _caretRetryUntil = DateTime.UtcNow.AddMilliseconds(CaretRetryWindowMs);
            }

            // --------------------------------------------------
            // REFRESH + CURSOR HANDLING
            // --------------------------------------------------
            if (node.Refresh())
            {
                CheckAndUpdateCursorArgs(
                    og,
                    sendIfCursorFound: false,
                    e);

                // Issue #38: after an expansion in the middle of the text, keep the caret right
                // after the inserted text instead of moving it to the end of the field.
                if (_caretAfterExpansion >= 0 && _caretAfterExpansion <= og.Length && !og.Contains(CursorStr))
                {
                    CursorArgs.PutInt(AccessibilityNodeInfo.ActionArgumentSelectionStartInt, _caretAfterExpansion);
                    CursorArgs.PutInt(AccessibilityNodeInfo.ActionArgumentSelectionEndInt, _caretAfterExpansion);
                }
                _caretAfterExpansion = -1;

                _ = node.PerformAction(
                    Android.Views.Accessibility.Action.SetSelection,
                    CursorArgs);
            }
        }
        catch (Exception)
        {
        }
        finally
        {
            // Crucial: Prevent JNI leaks by disposing nodes allocated in this scope
            node?.Dispose();
            root?.Dispose();
        }
    }

    // Issue #50: place the caret on the event's field (or the focused field when the event has none).
    private void RetryCaret(AccessibilityEvent e, int position)
    {
        AccessibilityNodeInfo node = null;
        AccessibilityNodeInfo root = null;
        try
        {
            node = e?.Source;
            if (node == null)
            {
                root = RootInActiveWindow;
                node = root == null ? null : FindFocusedEditText(root);
            }
            if (node == null)
            {
                return;
            }
            var args = new Bundle();
            args.PutInt(AccessibilityNodeInfo.ActionArgumentSelectionStartInt, position);
            args.PutInt(AccessibilityNodeInfo.ActionArgumentSelectionEndInt, position);
            _ = node.PerformAction(Android.Views.Accessibility.Action.SetSelection, args);
        }
        catch (Exception)
        {
        }
        finally
        {
            node?.Dispose();
            root?.Dispose();
        }
    }

    // Issue #38: caret position in the field that raised the event, or -1 if unknown.
    private static int GetCaretPosition(AccessibilityEvent e)
    {
        try
        {
            using AccessibilityNodeInfo source = e?.Source;
            return source?.TextSelectionStart ?? -1;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    // Issue #69: same separator set that "word: true" uses.
    private static bool IsWordSeparator(char c)
    {
        return _separators.Contains(c.ToString());
    }

    private void AddTextView(LinearLayout row, string word)
    {
        _ = row.Post(() =>
        {
            row.AddView(new TextView(BaseContext)
            {
                Text = word,
            });
        });
    }

    private void CheckAndUpdateCursorArgs(string og, bool sendIfCursorFound, AccessibilityEvent e)
    {
        // Issue #61: ignore "$|$" markers that Expandroid did not just insert.
        if (sendIfCursorFound && DateTime.UtcNow > _cursorPendingUntil)
        {
            sendIfCursorFound = false;
        }
        // Issue #61: ...and only while the field still holds exactly what we inserted.
        if (sendIfCursorFound && og != _cursorPendingText)
        {
            sendIfCursorFound = false;
        }
        int startIndex = og.IndexOf(CursorStr);
        CursorArgs.Remove(AccessibilityNodeInfo.ActionArgumentSelectionStartInt);
        CursorArgs.Remove(AccessibilityNodeInfo.ActionArgumentSelectionEndInt);
        if (startIndex != -1)
        {
            CursorArgs.PutInt(AccessibilityNodeInfo.ActionArgumentSelectionStartInt, startIndex);
            CursorArgs.PutInt(AccessibilityNodeInfo.ActionArgumentSelectionEndInt, startIndex + CursorStr.Length);
            if (sendIfCursorFound)
            {
                _ = e.Source.PerformAction(Android.Views.Accessibility.Action.SetSelection, CursorArgs);
                // Issue #61: the pending marker has been handled; stop selecting markers.
                _cursorPendingUntil = DateTime.MinValue;
            }
        }
        else
        {
            CursorArgs.PutInt(AccessibilityNodeInfo.ActionArgumentSelectionStartInt, og.Length);
            CursorArgs.PutInt(AccessibilityNodeInfo.ActionArgumentSelectionEndInt, og.Length);
        }
    }

    private async Task<string> ParseItemAsync(Var item, string replace)
    {
        try
        {
            if (item.Type is not null)
            {
                // Issues #27 / #63: date variables with an espanso "locale", or the %x / %X
                // locale tokens, are formatted for that culture. Others use the path below.
                if (item.Type == "date" && item.Params is not null &&
                    (!string.IsNullOrWhiteSpace(item.Params.Locale) || Utils.HasLocaleTokens(item.Params.Format)))
                {
                    string localDate = Utils.FormatDate(DateTime.Now + TimeSpan.FromSeconds(item.Params.Offset), item.Params.Format, item.Params.Locale);
                    return replace.Replace(WrapName(item.Name), localDate);
                }
                switch (item.Type)
                {
                    case "echo":
                        replace = replace.Replace(WrapName(item.Name), item.Params.Echo);
                        break;
                    case "random":
                        List<string> choices = item.Params.Choices;
                        replace = replace.Replace(WrapName(item.Name), choices[RandomNumberGenerator.GetInt32(0, choices.Count)]);
                        break;
                    case "clipboard":
                        //if (Clipboard.Default.HasText)
                        {
                            ShowTemporaryForm();
                            var clip = await Clipboard.Default.GetTextAsync();
                            replace = replace.Replace(WrapName(item.Name), clip);
                            RemoveTemporaryForm();
                        }
                        break;
                    case "date":
                        Params param = item.Params;
                        string date = (DateTime.Now + TimeSpan.FromSeconds(param.Offset)).ToString(param.Format);
                        replace = replace.Replace(WrapName(item.Name), date);
                        break;
                    default:
                        break;
                }
            }
            return replace;
        }
        catch (Exception)
        {
            return null;
        }
    }
    private static string WrapName(string name)
    {
        return "{{" + name + "}}";
    }
    public override void OnInterrupt()
    {
        //throw new NotImplementedException();
    }

    protected override void OnServiceConnected()
    {
        base.OnServiceConnected();
        _ = WeakReferenceMessenger.Default.Send(new AcServiceMessage(("_", null)));
        var linearLayout = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical
        };
        layoutParams = new WindowManagerLayoutParams
        {
            Type = WindowManagerTypes.AccessibilityOverlay,
            Format = Format.Translucent,
            Width = ViewGroup.LayoutParams.WrapContent,
            Height = ViewGroup.LayoutParams.WrapContent,
            Gravity = GravityFlags.Top
        };
        LayoutInflater inflater = LayoutInflater.From(this);
        floatView = inflater.Inflate(Microsoft.Maui.Resource.Layout.floatview, linearLayout);
        Android.Widget.ImageButton closeBtn = floatView.FindViewById<Android.Widget.ImageButton>(Microsoft.Maui.Resource.Id.close_button);
        if (closeBtn != null)
        {
            closeBtn.Click += (sender, e) =>
            {
                windowManager.RemoveView(floatView);
                rowContainer.RemoveAllViewsInLayout();
                skipNextFormEvent = true;
            };
            floatView.SetOnTouchListener(this);
            rowContainer = floatView.FindViewById<LinearLayout>(Microsoft.Maui.Resource.Id.rowContainer);
            windowManager = GetSystemService(WindowService).JavaCast<IWindowManager>();
        }
    }

    // Android re-creates the service when it rebinds it (service switched off and on, process
    // restarted, an automation tool connecting). Without this the old instance stayed registered
    // with WeakReferenceMessenger, kept its own copy of the rules and kept answering the app's
    // messages, so instances piled up.
    public override void OnDestroy()
    {
        WeakReferenceMessenger.Default.UnregisterAll(this);
        base.OnDestroy();
    }

    public override bool OnUnbind(Intent intent)
    {
        try
        {
            if (floatView != null && GetSystemService(Context.WindowService) is IWindowManager windowManager)
            {
                windowManager.RemoveView(floatView);
                floatView = null;
            }
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("Expandroid", $"OnUnbind cleanup failed: {ex}");
        }
        return base.OnUnbind(intent);
    }
    public bool OnTouch(Android.Views.View v, MotionEvent e)
    {
        MotionEventActions action = e.Action;

        switch (action)
        {
            case MotionEventActions.Down:
                xDown = e.RawX;
                yDown = e.RawY;
                return true;
            case MotionEventActions.Move:
                float deltaX = e.RawX - xDown;
                float deltaY = e.RawY - yDown;

                layoutParams.X += (int)deltaX;
                layoutParams.Y += (int)deltaY;

                windowManager.UpdateViewLayout(floatView, layoutParams);

                xDown = e.RawX;
                yDown = e.RawY;
                return true;
            default:
                return false;
        }
    }
}
