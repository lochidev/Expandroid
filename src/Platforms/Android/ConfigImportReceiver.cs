using Android.App;
using Android.Content;
using Android.OS;
using CommunityToolkit.Mvvm.Messaging;
using Expandroid.Models;
using System.Text.Json;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

[BroadcastReceiver(Enabled = true, Exported = true, Name = "com.dingleinc.texttoolspro.ConfigImportReceiver")]
[IntentFilter(new[] { "com.dingleinc.texttoolspro.IMPORT_CONFIG" })]
public class ConfigImportReceiver : BroadcastReceiver
{
    // Tasker and MacroDroid package names (restored allow-list, see IsSenderAllowed)
    private static readonly string[] AllowedPackages = new[]
    {
        "net.dinglisch.android.taskerm",    // Tasker
        "com.arlosoft.macrodroid",           // MacroDroid
        "com.dingleinc.texttoolspro"
    };
    // Name of the optional shared secret (set in the app; passed by Tasker as the "token" extra).
    public const string ImportTokenPreference = "importToken";
    public const string ImportTokenExtra = "token";

    // Decides whether this broadcast may replace the config.
    // The old Binder.CallingUid check (kept commented out in OnReceive) cannot work: OnReceive
    // does not run inside a binder call from the sender, so CallingUid is always Expandroid's own
    // uid and every sender passed. What does work:
    //  - Android 14+: SentFromPackage names the sender, but only if it opted in to share its
    //    identity (BroadcastOptions.setShareIdentityEnabled). Tasker/MacroDroid normally don't.
    //  - A secret the user sets in Expandroid and passes from Tasker as the "token" extra.
    // Rules: an allow-listed sender, or a matching token, is accepted. If a token is configured,
    // anything else is rejected. Without a token, an identified sender that is not on the list is
    // rejected and an unidentified sender is accepted (the behaviour before this change, so
    // existing Tasker setups keep working).
    private string IsSenderAllowed(Intent intent)
    {
        string sender = null;
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
        {
            sender = SentFromPackage;
        }
        if (sender is not null && AllowedPackages.Contains(sender))
        {
            return null;
        }
        string expected = Microsoft.Maui.Storage.Preferences.Default.Get(ImportTokenPreference, "");
        if (!string.IsNullOrEmpty(expected))
        {
            string given = intent.GetStringExtra(ImportTokenExtra) ?? "";
            bool match = System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes(given), System.Text.Encoding.UTF8.GetBytes(expected));
            return match ? null : "rejected: missing or wrong token";
        }
        if (sender is not null)
        {
            return "rejected: sender not allowed (" + sender + ")";
        }
        return null;
    }
    private void SendMessage(string cmd, Match value)
    {
        _ = WeakReferenceMessenger.Default.Send(new AcServiceMessage((cmd, value)));
    }
    public override void OnReceive(Context context, Intent intent)
    {
        // Only check on Android 4.4+ (API 19+)
        if (Build.VERSION.SdkInt >= BuildVersionCodes.JellyBeanMr1)
        {
            //int callingUid = Binder.CallingUid;
            //var pm = context.PackageManager;
            //var packages = pm.GetPackagesForUid(callingUid);
            //if (packages == null || !packages.Any(pkg => AllowedPackages.Contains(pkg)))
            //    return;
            string rejection = IsSenderAllowed(intent);
            if (rejection is not null)
            {
                Android.Util.Log.Warn("Expandroid", "IMPORT_CONFIG " + rejection);
                Intent rejectedIntent = new("com.dingleinc.texttoolspro.CONFIG_RESULT");
                _ = rejectedIntent.PutExtra("status", rejection);
                context.SendBroadcast(rejectedIntent);
                return;
            }
            string configStr = intent.GetStringExtra("config_string");
            if (!string.IsNullOrEmpty(configStr))
            {
                try
                {
                    IDeserializer deserializer = new DeserializerBuilder()
                                .WithNamingConvention(UnderscoredNamingConvention.Instance).IgnoreUnmatchedProperties()
                                .Build();
                    DictWrapper localDict = deserializer.Deserialize<DictWrapper>(configStr);
                    foreach (Match item in localDict.Matches)
                    {
                        if (item.Vars is not null)
                        {
                            bool notSupported = item.Replace is null;
                            foreach (Var x in item.Vars)
                            {
                                if (x.Type is not null)
                                {
                                    if (!AppSettings.SupportedList.Contains(x.Type))
                                    {
                                        notSupported = true;
                                        break;
                                    }
                                    else if (x.Type == "date")
                                    {
                                        try
                                        {
                                            x.Params.Format = Utils.GetTheRealFormat(x.Params.Format);
                                        }
                                        catch (Exception)
                                        {
                                            throw new Exception("Please make sure date extension parameter formats are present!");
                                        }
                                    }
                                }
                            }
                            if (notSupported)
                            {
                                continue;
                            }
                        }
                    }
                    if (localDict.Global_vars is not null)
                    {
                        string str = JsonSerializer.Serialize(localDict.Global_vars);
                        File.WriteAllText(AppSettings.GlobalVarsPath, str);
                        _ = WeakReferenceMessenger.Default.Send(new AcGlobalsMessage(localDict.Global_vars));
                    }
                    Dictionary<string, Match> dict = [];
                    foreach (Match match in localDict.Matches)
                    {
                        dict.Add(match.Trigger, match);
                    }
                    string jsonStr = JsonSerializer.Serialize(dict);
                    File.WriteAllText(AppSettings.DictPath, jsonStr);
                    SendMessage("Reset", new Match());
                    Intent resultIntent = new("com.dingleinc.texttoolspro.CONFIG_RESULT");
                    _ = resultIntent.PutExtra("status", 0); // or 1 for failure
                    context.SendBroadcast(resultIntent);

                }
                catch (Exception e)
                {
                    Intent resultIntent = new("com.dingleinc.texttoolspro.CONFIG_RESULT");
                    _ = resultIntent.PutExtra("status", e.Message); // or 1 for failure
                    context.SendBroadcast(resultIntent);
                }
            }

        }
    }
}