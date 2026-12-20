using WindEngine.App.Services;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using System.Text.Json.Nodes;

[assembly: UsesPermission("android.permission.POST_NOTIFICATIONS")]
[assembly: UsesPermission("android.permission.RECEIVE_BOOT_COMPLETED")]

namespace WindEngine.Platforms.Android;

internal sealed class AndroidNotifications
{
    internal const string Channel = "wind-local-reminders", Activation = "WindEngine.NotificationActivation";
    private const string Post = "android.permission.POST_NOTIFICATIONS";
    private const int PermissionRequest = 0x5731;
    private readonly EngineActivity activity;
    private TaskCompletionSource<bool> permission;
    internal SystemNotifications Service { get; }

    internal AndroidNotifications(EngineActivity activity)
    {
        this.activity = activity;
        Service = new(NotificationDelivery.SystemScheduled, RequestAsync, items =>
            Task.FromResult(WindReminderReceiver.Replace(activity, items)));
    }

    internal void TakeActivation(Intent? intent)
    {
        if (intent?.GetStringExtra(Activation) is not { } value) return;
        intent.RemoveExtra(Activation);
        Service.ReceiveActivation(value);
    }

    internal static bool Allowed(Context context) =>
        (!OperatingSystem.IsAndroidVersionAtLeast(33) || context.CheckSelfPermission(Post) == Permission.Granted) &&
        (!OperatingSystem.IsAndroidVersionAtLeast(24) || ((NotificationManager)context.GetSystemService(Context.NotificationService)).AreNotificationsEnabled());

    private Task<bool> RequestAsync()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33) || activity.CheckSelfPermission(Post) == Permission.Granted)
            return Task.FromResult(Allowed(activity));
        if (permission != null) return permission.Task;
        var request = permission = new(TaskCreationOptions.RunContinuationsAsynchronously);
        activity.RunOnUiThread(() => activity.RequestPermissions([Post], PermissionRequest));
        return request.Task;
    }
    internal bool CompletePermission(int code)
    {
        if (code != PermissionRequest) return false;
        permission?.TrySetResult(Allowed(activity));
        permission = null;
        return true;
    }
    internal void Close() => permission?.TrySetResult(false);
}

[BroadcastReceiver(Enabled = true, Exported = false)]
[IntentFilter([Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced])]
public sealed class WindReminderReceiver : BroadcastReceiver
{
    private const string Store = "wind_notifications", Plan = "pending";
    private static readonly object gate = new();
    private static JsonArray ReadPlan(Context c) =>
        JsonNode.Parse(c.GetSharedPreferences(Store,FileCreationMode.Private).GetString(Plan,"[]"))!.AsArray();

    internal static bool Replace(Context c, IReadOnlyList<LocalNotification> items)
    {
        lock (gate)
        {
            var old = ReadPlan(c);
            var next = new JsonArray();
            if (AndroidNotifications.Allowed(c))
            {
                foreach (var item in items)
                {
                    // Use JsonArray.Add(JsonNode) to avoid reflection-based serialization under NativeAOT.
                    JsonNode entry = new JsonObject
                    {
                        ["key"] = Guid.NewGuid().ToString("N"),
                        ["due"] = item.Due.ToUnixTimeMilliseconds(),
                        ["title"] = item.Title,
                        ["body"] = item.Body,
                        ["payload"] = item.Payload
                    };
                    next.Add(entry);
                }
            }
            if (!Save(c,next)) return false;
            var alarms = (AlarmManager)c.GetSystemService(Context.AlarmService);
            var manager = (NotificationManager)c.GetSystemService(Context.NotificationService);
            foreach (var entry in old)
            {
                string key=(string)entry["key"];
                using var existing = AlarmIntent(c,key,PendingIntentFlags.NoCreate);
                if (existing != null) { alarms.Cancel(existing); existing.Cancel(); }
                manager.Cancel(key,1);
            }
            try { foreach (var entry in next) Schedule(c,alarms,entry); }
            catch { Save(c,new()); throw; } // Already-issued alarms validate the saved generation at delivery.
            return items.Count == next.Count;
        }
    }

    private static bool Save(Context c,JsonArray plan) =>
        c.GetSharedPreferences(Store,FileCreationMode.Private).Edit().PutString(Plan,plan.ToJsonString()).Commit();

    private static PendingIntent AlarmIntent(Context c,string key,PendingIntentFlags flags)
    {
        using var intent = new Intent(c,typeof(WindReminderReceiver));
        intent.SetData(global::Android.Net.Uri.Parse("wind-reminder://alarm/"+key));
        return PendingIntent.GetBroadcast(c,0,intent,flags | PendingIntentFlags.Immutable);
    }

    private static void Schedule(Context c,AlarmManager manager,JsonNode entry)
    {
        long due=(long)entry["due"];
        if (due <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) return;
        using var alarm = AlarmIntent(c,(string)entry["key"],PendingIntentFlags.UpdateCurrent);
        if (OperatingSystem.IsAndroidVersionAtLeast(23)) manager.SetAndAllowWhileIdle(AlarmType.RtcWakeup,due,alarm);
        else manager.Set(AlarmType.RtcWakeup,due,alarm);
    }

    public override void OnReceive(Context? c, Intent? intent)
    {
        if (c == null || intent == null) return;
        lock (gate)
        {
            var plan = ReadPlan(c);
            if (intent.Action is Intent.ActionBootCompleted or Intent.ActionMyPackageReplaced)
            {
                var alarms = (AlarmManager)c.GetSystemService(Context.AlarmService);
                foreach (var entry in plan) Schedule(c,alarms,entry);
                return;
            }
            string key=intent.Data?.LastPathSegment;
            var item=plan.FirstOrDefault(n => (string)n["key"] == key);
            if (item == null || !AndroidNotifications.Allowed(c)) return;
            var manager=(NotificationManager)c.GetSystemService(Context.NotificationService);
            using var builder = OperatingSystem.IsAndroidVersionAtLeast(26)
                ? CreateBuilder(c,manager) : new Notification.Builder(c);
            builder.SetSmallIcon(c.ApplicationInfo.Icon != 0 ? c.ApplicationInfo.Icon : global::Android.Resource.Drawable.IcDialogInfo)
                .SetContentTitle((string)item["title"]).SetContentText((string)item["body"]).SetAutoCancel(true)
                .SetStyle(new Notification.BigTextStyle().BigText((string)item["body"]));
            using var launch = c.PackageManager.GetLaunchIntentForPackage(c.PackageName);
            if (launch != null)
            {
                launch.SetData(global::Android.Net.Uri.Parse("wind-reminder://open/"+key));
                launch.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
                launch.PutExtra(AndroidNotifications.Activation,(string)item["payload"]);
                using var tap=PendingIntent.GetActivity(c,0,launch,PendingIntentFlags.UpdateCurrent|PendingIntentFlags.Immutable);
                builder.SetContentIntent(tap);
            }
            manager.Notify(key,1,builder.Build());
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android26.0")]
    private static Notification.Builder CreateBuilder(Context c,NotificationManager manager)
    {
        using var channel = new NotificationChannel(AndroidNotifications.Channel,"Reminders",NotificationImportance.Default);
        manager.CreateNotificationChannel(channel);
        return new Notification.Builder(c,AndroidNotifications.Channel);
    }
}
