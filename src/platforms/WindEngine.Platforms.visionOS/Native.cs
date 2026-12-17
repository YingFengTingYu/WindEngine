using System.Runtime.InteropServices;
using WindEngine.App.Services;
using WindEngine.UI.Geometry;

namespace WindEngine.Platforms.visionOS
{
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct FrameInfo
        {
            internal double Timestamp;
            internal int Width, Height;
            internal float Left, Top, Right, Bottom;
            internal UiThickness Insets => new(Left, Top, Right, Bottom);
        }

        [StructLayout(LayoutKind.Sequential)]
        internal unsafe struct Callbacks
        {
            internal nint Context;
            internal delegate* unmanaged<nint, nint, FrameInfo*, int> Frame;
            internal delegate* unmanaged<nint, int, void> Active;
            internal delegate* unmanaged<nint, void> Disconnect;
            internal delegate* unmanaged<nint, void> Pump;
            internal delegate* unmanaged<nint, int, nuint, float, float, void> Touch;
            internal delegate* unmanaged<nint, nint, int, int, int, int, void> Text;
            internal delegate* unmanaged<nint, nint, int, int, nint, int, int> ShouldChangeText;
            internal delegate* unmanaged<nint, float*, int, void> Audio;
        }

        internal static unsafe Task<bool> OpenUrl(Uri url) =>
            Begin(context => WindVisionOpenUrl(url.AbsoluteUri, context, &Complete));

        internal static unsafe SystemNotifications Notifications() => new(NotificationDelivery.SystemScheduled,
            () => Begin(context => WindVisionRequestNotifications(context, &Complete)), ReplaceNotifications);

        private static Task<bool> Begin(Action<nint> start)
        {
            TaskCompletionSource<bool> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
            GCHandle handle = GCHandle.Alloc(result);
            try { start(GCHandle.ToIntPtr(handle)); }
            catch { handle.Free(); throw; }
            return result.Task;
        }

        [UnmanagedCallersOnly]
        private static void Complete(nint context, int success)
        {
            GCHandle handle = GCHandle.FromIntPtr(context);
            var result = (TaskCompletionSource<bool>)handle.Target!;
            handle.Free();
            result.TrySetResult(success != 0);
        }

        internal static Task ShowException(string title, Exception error)
        {
            WindVisionShowException(title, error.ToString());
            return Task.CompletedTask;
        }

        private static async Task<bool> ReplaceNotifications(IReadOnlyList<LocalNotification> items)
        {
            string[] ids = items.Select(_ => "wind.local." + Guid.NewGuid().ToString("N")).ToArray();
            WindVisionReplaceNotificationIds(string.Join(',', ids));
            bool[] results = await Task.WhenAll(items.Select((item, index) => Schedule(item, ids[index]))).ConfigureAwait(false);
            if (results.All(success => success))
            {
                return true;
            }

            WindVisionReplaceNotificationIds("");
            return false;
        }

        private static unsafe Task<bool> Schedule(LocalNotification item, string id) =>
            Begin(context => WindVisionSchedule(context, &Complete, id, item.Due.ToUnixTimeMilliseconds() / 1000.0,
                item.Title, item.Body, item.Payload));

        [DllImport("__Internal")] internal static extern unsafe void WindVisionDrainNotifications(nint context, delegate* unmanaged<nint, nint, void> receive);
        [DllImport("__Internal")] private static extern unsafe void WindVisionRequestNotifications(nint context, delegate* unmanaged<nint, int, void> complete);
        [DllImport("__Internal")] private static extern void WindVisionReplaceNotificationIds(string ids);
        [DllImport("__Internal")]
        private static extern unsafe void WindVisionSchedule(nint context, delegate* unmanaged<nint, int, void> complete,
            string id, double due, string title, string body, string payload);
        [DllImport("__Internal")] private static extern unsafe void WindVisionOpenUrl(string url, nint context, delegate* unmanaged<nint, int, void> complete);
        [DllImport("__Internal")] private static extern void WindVisionShowException(string title, string message);
#if WIND_VISION_SDK
        [DllImport("__Internal")] internal static extern unsafe void WindVisionConfigure(Callbacks* callbacks, int fps);
#else
        [DllImport("__Internal")] internal static extern unsafe int WindVisionRun(Callbacks* callbacks, int fps);
#endif
        [DllImport("__Internal")] internal static extern void WindVisionWake();
        [DllImport("__Internal")] internal static extern void WindVisionStop();
        [DllImport("__Internal")] internal static extern nint WindVisionWindow();
        [DllImport("__Internal")] internal static extern nint WindVisionHome();
#if !WIND_VISION_SDK
        [DllImport("__Internal")] internal static extern nint WindVisionBundle();
        [DllImport("__Internal")] internal static extern nint WindVisionLanguage();
#endif
        [DllImport("__Internal")] internal static extern int WindVisionExcludeBackup(string directory);
    }
}
