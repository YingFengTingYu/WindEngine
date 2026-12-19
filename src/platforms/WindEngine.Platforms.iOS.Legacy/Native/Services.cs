namespace WindEngine.Platforms.iOS.Legacy;

internal static unsafe partial class ManagedHost
{
    static nint motion;
    static string? notification;
    static TaskCompletionSource<bool>? permission;

    internal static void SetGravityActive(int enabled)
    {
        if (enabled == 0)
        {
            CMMotionManager.StopDeviceMotionUpdates(motion);
            CMMotionManager.StopAccelerometerUpdates(motion);
            NSObject.Release(motion);
            motion = 0;
            return;
        }
        if (motion != 0) return;
        motion = New("CMMotionManager");
        CMMotionManager.SetDeviceMotionUpdateInterval(motion, 1.0 / 60);
        CMMotionManager.SetAccelerometerUpdateInterval(motion, 1.0 / 60);
        if (CMMotionManager.IsDeviceMotionAvailable(motion) != 0)
            CMMotionManager.StartDeviceMotionUpdatesUsingReferenceFrame(motion, 1);
        else if (CMMotionManager.IsAccelerometerAvailable(motion) != 0)
            CMMotionManager.StartAccelerometerUpdates(motion);
    }
    internal static int ReadGravity(out float x, out float y, out float z, out double time, out int fused, out int turns)
    {
        fused = CMMotionManager.IsDeviceMotionActive(motion);
        nint item = fused != 0 ? CMMotionManager.DeviceMotion(motion) : CMMotionManager.AccelerometerData(motion);
        Acceleration a = fused != 0 ? CMDeviceMotion.Gravity(item) : CMAccelerometerData.Acceleration(item);
        x = (float)a.X; y = (float)a.Y; z = (float)a.Z;
        time = CMLogItem.Timestamp(item);
        turns = UIViewController.InterfaceOrientation(UIWindow.RootViewController(window)) switch { 4 => 1, 2 => 2, 3 => 3, _ => 0 };
        return item == 0 ? 0 : 1;
    }
    static nint Payload(nint note) => NSDictionary.ObjectForKey(UILocalNotification.UserInfo(note), ObjC.String("windPayload"));
    static void TakeNote(nint note) { if (ObjC.Text(Payload(note)) is string value) notification = value; }
    internal static string? TakeNotification() => Interlocked.Exchange(ref notification, null);

    [UnmanagedCallersOnly]
    static void Received(nint self, nint cmd, nint app, nint note)
    {
        try { if (UIApplication.ApplicationState(app) != 0) TakeNote(note); }
        catch (Exception e) { Failure(e); }
    }
    [UnmanagedCallersOnly]
    static void Registered(nint self, nint cmd, nint app, nint settings)
    {
        var pending = Interlocked.Exchange(ref permission, null);
        if (pending == null) return;
        try { pending.TrySetResult((UIUserNotificationSettings.Types(settings) & 4) != 0); }
        catch (Exception e) { pending.TrySetException(e); }
    }
    internal static Task<bool> AllowNotifications()
    {
        var request = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var existing = Interlocked.CompareExchange(ref permission, request, null);
        if (existing != null) return existing.Task;
        void Present()
        {
            if (permission != request) return;
            try
            {
                nint app = UIApplication.SharedApplication();
                if (Responds(app, "registerUserNotificationSettings:"))
                {
                    UIApplication.RegisterUserNotificationSettings(app, UIUserNotificationSettings.SettingsForTypes(6, 0));
                    return;
                }
                request.TrySetResult(true); // iOS 7 has no permission dialog.
            }
            catch (Exception e) { request.TrySetException(e); }
            Interlocked.CompareExchange(ref permission, null, request);
        }
        try { if (NSThread.IsMainThread() != 0) Present(); else OnMain(Present); }
        catch
        {
            Interlocked.CompareExchange(ref permission, null, request);
            throw;
        }
        return request.Task;
    }
    internal static void ClearNotifications()
    {
        nint app = UIApplication.SharedApplication(), notes = UIApplication.ScheduledLocalNotifications(app);
        for (nuint i = 0, n = NSArray.Count(notes); i < n; i++)
        {
            var note = NSArray.ObjectAtIndex(notes, i);
            if (Payload(note) != 0) UIApplication.CancelLocalNotification(app, note);
        }
    }
    internal static void AddNotification(double time, string title, string body, string payload)
    {
        nint note = NSObject.Autorelease(New("UILocalNotification"));
        if (Responds(note, "setAlertTitle:")) UILocalNotification.SetAlertTitle(note, ObjC.String(title));
        UILocalNotification.SetAlertBody(note, ObjC.String(body));
        UILocalNotification.SetFireDate(note, NSDate.DateWithTimeIntervalSince1970(time));
        UILocalNotification.SetSoundName(note, Field("UILocalNotificationDefaultSoundName"));
        UILocalNotification.SetUserInfo(note, NSDictionary.DictionaryWithObject(ObjC.String(payload), ObjC.String("windPayload")));
        UIApplication.ScheduleLocalNotification(UIApplication.SharedApplication(), note);
    }
}
