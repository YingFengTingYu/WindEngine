namespace WindEngine.Platforms.Switch.Homebrew
{
    internal static unsafe partial class SwitchNative
    {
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
    }
}
