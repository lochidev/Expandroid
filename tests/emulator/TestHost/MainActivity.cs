using Android.Content;
using Android.Text;
using Android.Util;
using Android.Views;

namespace Expandroid.TestHost;

/// <summary>
/// One focused EditText. Every change is logged as "TEXT:&lt;base64 utf-8&gt;" under tag EXPTEST.
/// "adb shell am start -n com.expandroid.testhost/.MainActivity --ez clear true" empties it.
/// "--es send_config &lt;yaml&gt; [--es send_token &lt;code&gt;]" makes this app send IMPORT_CONFIG itself,
/// like Tasker would, but identifying itself as the sender on Android 14+ (tests the allow-list).
/// </summary>
[Activity(Name = "com.expandroid.testhost.MainActivity", Label = "Expandroid Test Host", MainLauncher = true,
    Exported = true, LaunchMode = Android.Content.PM.LaunchMode.SingleTop,
    WindowSoftInputMode = SoftInput.StateAlwaysVisible)]
public class MainActivity : Activity
{
    private const string Tag = "EXPTEST";
    private EditText input;

    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var layout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        layout.SetPadding(32, 96, 32, 32);
        layout.AddView(new TextView(this) { Text = "Expandroid emulator test host" });

        input = new EditText(this)
        {
            Id = Resource.Id.test_input,
            InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine | InputTypes.TextFlagNoSuggestions,
            Hint = "type here",
        };
        input.AfterTextChanged += (_, e) => Report(e.Editable?.ToString() ?? "");
        layout.AddView(input, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        SetContentView(layout);
        input.RequestFocus();
        Report("");
    }

    protected override void OnNewIntent(Intent intent)
    {
        base.OnNewIntent(intent);
        if (intent?.GetBooleanExtra("clear", false) == true)
        {
            input.Text = "";
        }
        string config = intent?.GetStringExtra("send_config");
        if (config is not null)
        {
            SendImport(config, intent.GetStringExtra("send_token"));
        }
        input.RequestFocus();
        Report(input.Text ?? "");
    }

    private void SendImport(string config, string token)
    {
        var import = new Intent("com.dingleinc.texttoolspro.IMPORT_CONFIG");
        import.SetComponent(new ComponentName("com.dingleinc.texttoolspro", "com.dingleinc.texttoolspro.ConfigImportReceiver"));
        import.AddFlags(ActivityFlags.IncludeStoppedPackages);
        import.PutExtra("config_string", config);
        if (!string.IsNullOrEmpty(token))
        {
            import.PutExtra("token", token);
        }
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
        {
            BroadcastOptions options = BroadcastOptions.MakeBasic();
            options.SetShareIdentityEnabled(true);
            SendBroadcast(import, null, options.ToBundle());
        }
        else
        {
            SendBroadcast(import);
        }
        Log.Info(Tag, "SENT_IMPORT");
    }

    private static void Report(string text)
    {
        Log.Info(Tag, "TEXT:" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text)));
    }
}
