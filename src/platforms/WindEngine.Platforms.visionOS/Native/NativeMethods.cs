using System.Runtime.InteropServices;

namespace WindEngine.Platforms.iOS.Legacy
{
    internal static unsafe class NativeMethods
    {
        [DllImport("__Internal")] internal static extern void WindLegacy_AllowNotifications(delegate* unmanaged[Cdecl]<int, void> reply);
        [DllImport("__Internal")] internal static extern void WindLegacy_ClearNotifications();
        [DllImport("__Internal")] internal static extern void WindLegacy_AddNotification(double unixTime,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string title, [MarshalAs(UnmanagedType.LPUTF8Str)] string body,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string payload);
        [DllImport("__Internal")] internal static extern nint WindLegacy_TakeNotification();

        [StructLayout(LayoutKind.Sequential)]
        internal struct Callbacks
        {
            internal nint UserData;
            internal delegate* unmanaged[Cdecl]<nint, int, int, void> Ready;
            internal delegate* unmanaged[Cdecl]<nint, double, int, int, uint, void> Frame;
            internal delegate* unmanaged[Cdecl]<nint, int, void> Active;
            internal delegate* unmanaged[Cdecl]<nint, int, nuint, float, float, void> Touch;
            internal delegate* unmanaged[Cdecl]<nint, nint, int, int, int, int, void> Text;
            internal delegate* unmanaged[Cdecl]<nint, float*, int, void> Audio;
            internal delegate* unmanaged[Cdecl]<nint, void> Pump;
            internal delegate* unmanaged[Cdecl]<nint, nint, int, int, nint, int, int> ShouldChangeText;
        }

        [DllImport("__Internal")]
        internal static extern int WindLegacy_Run(Callbacks* callbacks);
        [DllImport("__Internal")]
        internal static extern nint WindLegacy_Bundle();
        [DllImport("__Internal")]
        internal static extern nint WindLegacy_Home();
        [DllImport("__Internal")]
        internal static extern int WindLegacy_ExcludeBackup([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
        [DllImport("__Internal")]
        internal static extern nint WindLegacy_Language();
        [DllImport("__Internal")]
        internal static extern int WindLegacy_IsPad();
        [DllImport("__Internal")]
        internal static extern int WindLegacy_IsLandscapeRight();
        [DllImport("__Internal")]
        internal static extern void WindLegacy_SetGravityActive(int active);
        [DllImport("__Internal")]
        internal static extern int WindLegacy_IsApplicationActive();
        [DllImport("__Internal")]
        internal static extern int WindLegacy_ReadGravity(out float x, out float y, out float z, out double timestamp, out int fused, out int turns);
        [DllImport("__Internal")]
        internal static extern int WindLegacy_IsMainThread();
        [DllImport("__Internal")]
        internal static extern void WindLegacy_WakeMain();
        [DllImport("__Internal")]
        internal static extern void WindLegacy_ShowError([MarshalAs(UnmanagedType.LPUTF8Str)] string message);
        [DllImport("__Internal")]
        internal static extern void WindLegacy_SetText([MarshalAs(UnmanagedType.LPUTF8Str)] string text, int start, int length,
            int multiline, int secure, int cancelMarkedText, int x, int y, int width, int height);
        [DllImport("__Internal")]
        internal static extern void WindLegacy_SetTextFocus(int enabled);
        [DllImport("__Internal")]
        internal static extern int WindLegacy_KeyboardHeight();
        [DllImport("__Internal")]
        internal static extern nint WindLegacy_CopyClipboardText();
        [DllImport("__Internal")]
        internal static extern void WindLegacy_FreeClipboardText(nint text);
        [DllImport("__Internal")]
        internal static extern void WindLegacy_SetClipboardText([MarshalAs(UnmanagedType.LPUTF8Str)] string text);
        [DllImport("__Internal")]
        internal static extern void WindLegacy_Vibrate();
        [DllImport("__Internal")]
        internal static extern int WindLegacy_StartAudio();
        [DllImport("__Internal")]
        internal static extern void WindLegacy_Stop();
        [DllImport("__Internal")]
        internal static extern void WindLegacy_SetAudioActive(int active);
    }
}
