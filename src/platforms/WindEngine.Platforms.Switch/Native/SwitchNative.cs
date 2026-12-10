using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Platforms.Switch
{
    internal static unsafe class SwitchNative
    {
        [DllImport("__Internal", EntryPoint = "wind_nx_get_system_language")]
        private static extern ulong GetSystemLanguageCode();

        internal static string GetSystemLanguage()
        {
            Span<byte> bytes = stackalloc byte[sizeof(ulong)];
            BinaryPrimitives.WriteUInt64LittleEndian(bytes, GetSystemLanguageCode());
            int end = bytes.IndexOf((byte)0);
            return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
        }

        [DllImport("__Internal", EntryPoint = "wind_nx_gl_init")]
        internal static extern int InitializeOpenGL();
        [DllImport("__Internal", EntryPoint = "wind_nx_gl_close")]
        internal static extern void ShutdownOpenGL();
        [DllImport("__Internal", EntryPoint = "wind_dk_present")]
        internal static extern int PresentDeko3d();
        [StructLayout(LayoutKind.Sequential)]
        internal struct InputSnapshot
        {
            public ulong Buttons;
            public int Connected;
            public int DeviceId;
            public int LeftX;
            public int LeftY;
            public int RightX;
            public int RightY;
            public int TouchCount;
            public fixed int Touches[16 * 3];
            public ulong KeyboardSamplingNumber;
            public fixed ulong KeyboardKeys[4];
            public ulong KeyboardModifiers;
            public ulong MouseSamplingNumber;
            public int MouseConnected;
            public int MouseX;
            public int MouseY;
            public uint MouseButtons;
            public int MouseWheelValue;
            public uint ControllerStyle;
            public int HorizontalMouseWheelValue;
        }

        [DllImport("__Internal", EntryPoint = "wind_nx_vibrate")]
        internal static extern uint Vibrate(int deviceId, int milliseconds);
        [DllImport("__Internal", EntryPoint = "wind_nx_set_motors")]
        internal static extern uint SetMotors(int deviceId, int milliseconds, float low, float high);
        [DllImport("__Internal", EntryPoint = "wind_nx_input_reset")]
        internal static extern void ResetInput();
        [DllImport("__Internal", EntryPoint = "wind_nx_read_device_gravity")]
        internal static extern int ReadDeviceGravity(out float x, out float y, out float z, out ulong sampleNumber);
        [DllImport("__Internal", EntryPoint = "wind_nx_stop_device_gravity")]
        internal static extern void StopDeviceGravity();
        [DllImport("__Internal", EntryPoint = "wind_nx_input_poll_additional")]
        internal static extern void PollAdditional(out InputSnapshot snapshot, int active, int slot);
        [DllImport("__Internal", EntryPoint = "wind_nx_poll")]
        internal static extern int Poll(out InputSnapshot snapshot, out int active);
        [DllImport("__Internal", EntryPoint = "wind_nx_gl_proc")]
        internal static extern nint GetProcAddress([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        [DllImport("__Internal", EntryPoint = "wind_nx_present")]
        internal static extern int Present();
        [DllImport("__Internal", EntryPoint = "wind_nx_keyboard")]
        private static extern uint ShowKeyboardNative([MarshalAs(UnmanagedType.LPUTF8Str)] string initialText, int maxLength,
            byte* output, int capacity, int multiline, int secure);

        internal static string ShowKeyboard(string initialText, int maxLength, bool multiline, bool secure)
        {
            byte[] bytes = new byte[0x1000];
            fixed (byte* output = bytes)
            {
                if (ShowKeyboardNative(initialText, maxLength, output, bytes.Length, multiline ? 1 : 0, secure ? 1 : 0) != 0)
                    return null;
            }

            int end = Array.IndexOf(bytes, (byte)0);
            return end >= 0 ? Encoding.UTF8.GetString(bytes, 0, end) : null;
        }

        [DllImport("__Internal", EntryPoint = "wind_nx_open_url")]
        internal static extern uint OpenUrl([MarshalAs(UnmanagedType.LPUTF8Str)] string url);

        [DllImport("__Internal", EntryPoint = "wind_nx_show_error")]
        internal static extern uint ShowError([MarshalAs(UnmanagedType.LPUTF8Str)] string title, [MarshalAs(UnmanagedType.LPUTF8Str)] string details);

        [DllImport("__Internal", EntryPoint = "wind_nx_diagnostics")]
        internal static extern int DiagnosticsEnabled();
    }
}
