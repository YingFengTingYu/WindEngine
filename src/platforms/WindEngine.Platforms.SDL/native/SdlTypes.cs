using System.Runtime.InteropServices;

namespace WindEngine.Platforms.SDL
{
    // Layouts and values follow the SDL 2.32.10 public C headers.
    internal struct SdlWindow { }
    internal struct SdlSurface { }
    internal struct SdlCursor { }
    internal struct SdlGameController { }
    internal struct SdlJoystick { }
    internal struct SdlSensor { }

    [Flags]
    public enum SdlMessageBoxFlags : uint
    {
        Error = 0x10,
        Warning = 0x20,
        Information = 0x40,
        ButtonsLeftToRight = 0x80,
        ButtonsRightToLeft = 0x100
    }

    internal enum SdlBool : int { False, True }
    internal enum SdlHintPriority : int { Override = 2 }
    internal enum SdlSensorType : int { Accelerometer = 1 }
    internal enum SdlAudioStatus : int { Stopped = 0 }
    internal enum SdlSystemCursor : int { Arrow = 0, IBeam = 1, Hand = 11 }
    internal enum SdlSysWmType : int { Windows = 1, X11 = 2, Cocoa = 4, Wayland = 6 }

    [Flags]
    internal enum SdlWindowFlags : uint
    {
        Fullscreen = 0x00000001,
        OpenGL = 0x00000002,
        Hidden = 0x00000008,
        Resizable = 0x00000020,
        FullscreenDesktop = Fullscreen | 0x00001000,
        AllowHighDpi = 0x00002000,
        Vulkan = 0x10000000
    }

    internal enum SdlGlAttribute : int
    {
        RedSize = 0,
        GreenSize = 1,
        BlueSize = 2,
        AlphaSize = 3,
        DoubleBuffer = 5,
        DepthSize = 6,
        StencilSize = 7,
        AcceleratedVisual = 15,
        ContextMajorVersion = 17,
        ContextMinorVersion = 18,
        ContextProfileMask = 21
    }

    internal enum SdlGlProfile : int { Core = 0x0001, ES = 0x0004 }
    internal enum SdlGameControllerAxis : int { LeftX, LeftY, RightX, RightY, TriggerLeft, TriggerRight }

    internal enum SdlGameControllerType : int
    {
        PS3 = 3,
        PS4 = 4,
        NintendoSwitchPro = 5,
        PS5 = 7,
        NintendoSwitchJoyconLeft = 11,
        NintendoSwitchJoyconRight = 12,
        NintendoSwitchJoyconPair = 13
    }

    internal enum SdlGameControllerButton : int
    {
        A,
        B,
        X,
        Y,
        Back,
        Start = 6,
        LeftStick,
        RightStick,
        LeftShoulder,
        RightShoulder,
        DPadUp,
        DPadDown,
        DPadLeft,
        DPadRight
    }

    internal enum SdlEventType : uint
    {
        Quit = 0x100,
        Window = 0x200,
        KeyDown = 0x300,
        KeyUp,
        TextEditing,
        TextInput,
        TextEditingExt = 0x305,
        MouseMotion = 0x400,
        MouseButtonDown,
        MouseButtonUp,
        MouseWheel,
        ControllerButtonDown = 0x651,
        ControllerDeviceAdded = 0x653,
        ControllerDeviceRemoved,
        FingerDown = 0x700,
        FingerUp,
        FingerMotion,
        SensorUpdate = 0x1200
    }

    internal enum SdlEventAction { Get = 2 }

    internal enum SdlWindowEventId : byte
    {
        Shown = 1,
        Hidden,
        Exposed,
        Resized = 5,
        SizeChanged,
        Minimized,
        Maximized,
        Restored,
        Leave = 11,
        FocusGained,
        FocusLost,
        Close,
        DisplayChanged = 18
    }

    internal enum SdlKeyCode : int
    {
        Backspace = '\b',
        Tab = '\t',
        Return = '\r',
        Escape = 27,
        Space = ' ',
        Digit0 = '0',
        Digit9 = '9',
        A = 'a',
        Z = 'z',
        Delete = 127,

        ScancodeMask = 1 << 30,
        CapsLock = ScancodeMask | 57,
        F1 = ScancodeMask | 58,
        F2,
        F3,
        F4,
        F5,
        F6,
        F7,
        F8,
        F9,
        F10,
        F11,
        F12,
        ScrollLock = ScancodeMask | 71,
        Pause,
        Insert,
        Home,
        PageUp,
        End = ScancodeMask | 77,
        PageDown,
        Right,
        Left,
        Down,
        Up,
        NumLockClear,
        KeypadDivide,
        KeypadMultiply,
        KeypadMinus,
        KeypadPlus,
        KeypadEnter,
        Keypad1,
        Keypad2,
        Keypad3,
        Keypad4,
        Keypad5,
        Keypad6,
        Keypad7,
        Keypad8,
        Keypad9,
        Keypad0,
        KeypadPeriod,
        LeftControl = ScancodeMask | 224,
        LeftShift,
        LeftAlt,
        LeftGui,
        RightControl,
        RightShift,
        RightAlt,
        RightGui
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SdlLocale
    {
        internal byte* Language;
        internal byte* Country;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlVersion
    {
        internal byte Major;
        internal byte Minor;
        internal byte Patch;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlSysWmInfo
    {
        internal SdlVersion Version;
        internal SdlSysWmType Subsystem;
        internal SdlSysWmInfoData Info;
    }

    // SDL reserves 64 bytes for all window-system variants, including on 32-bit targets.
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    internal struct SdlSysWmInfoData
    {
        [FieldOffset(0)] internal nint WindowsHandle;
        [FieldOffset(0)] internal nint CocoaWindow;
        [FieldOffset(0)] internal SdlX11Info X11;
        [FieldOffset(0)] internal SdlWaylandInfo Wayland;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlX11Info
    {
        internal nint Display;
        internal nuint Window; // X11 Window is unsigned long on Unix.
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlWaylandInfo
    {
        internal nint Display;
        internal nint Surface;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SdlDisplayMode
    {
        internal uint Format;
        internal int Width;
        internal int Height;
        internal int RefreshRate;
        internal void* DriverData;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct SdlRect(int x, int y, int width, int height)
    {
        internal readonly int X = x;
        internal readonly int Y = y;
        internal readonly int Width = width;
        internal readonly int Height = height;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SdlAudioSpec
    {
        internal int Frequency;
        internal ushort Format;
        internal byte Channels;
        internal byte Silence;
        internal ushort Samples;
        internal ushort Padding;
        internal uint Size;
        internal delegate* unmanaged[Cdecl]<void*, byte*, int, void> Callback;
        internal void* UserData;
    }

    // SDL_Event is a 56-byte union on platforms with pointers of at most eight bytes.
    [StructLayout(LayoutKind.Explicit, Size = 56)]
    internal struct SdlEvent
    {
        [FieldOffset(0)] internal SdlEventType Type;
        [FieldOffset(0)] internal SdlWindowEvent Window;
        [FieldOffset(0)] internal SdlKeyboardEvent Key;
        [FieldOffset(0)] internal SdlTextInputEvent Text;
        [FieldOffset(0)] internal SdlTextEditingEvent Edit;
        [FieldOffset(0)] internal SdlTextEditingExtEvent EditExt;
        [FieldOffset(0)] internal SdlMouseMotionEvent Motion;
        [FieldOffset(0)] internal SdlMouseButtonEvent Button;
        [FieldOffset(0)] internal SdlMouseWheelEvent Wheel;
        [FieldOffset(0)] internal SdlControllerDeviceEvent ControllerDevice;
        [FieldOffset(0)] internal SdlTouchFingerEvent TouchFinger;
        [FieldOffset(0)] internal SdlSensorEventData Sensor;
        [FieldOffset(0)] private SdlSensorEventPacked4 sensorPacked4;
        [FieldOffset(0)] private SdlSensorEvent sensorNative;

        // SDL's Windows headers use pack(4) for 32-bit builds (begin_code.h).
        internal readonly ulong SensorTimestampUs => OperatingSystem.IsWindows() && IntPtr.Size == 4
            ? sensorPacked4.TimestampUs
            : sensorNative.TimestampUs;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlWindowEvent
    {
        internal SdlEventType Type;
        internal uint Timestamp;
        internal uint WindowId;
        internal SdlWindowEventId Event;
        internal byte Padding1, Padding2, Padding3;
        internal int Data1, Data2;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlKeysym
    {
        internal int Scancode;
        internal int Sym;
        internal ushort Mod;
        internal uint Unused;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlKeyboardEvent
    {
        internal SdlEventType Type;
        internal uint Timestamp;
        internal uint WindowId;
        internal byte State, Repeat, Padding2, Padding3;
        internal SdlKeysym Keysym;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SdlTextInputEvent
    {
        internal SdlEventType Type;
        internal uint Timestamp;
        internal uint WindowId;
        internal fixed byte Text[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SdlTextEditingEvent
    {
        internal SdlEventType Type;
        internal uint Timestamp;
        internal uint WindowId;
        internal fixed byte Text[32];
        internal int Start, Length;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SdlTextEditingExtEvent
    {
        internal SdlEventType Type;
        internal uint Timestamp;
        internal uint WindowId;
        internal byte* Text;
        internal int Start, Length;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlMouseMotionEvent
    {
        internal SdlEventType Type;
        internal uint Timestamp, WindowId, Which, State;
        internal int X, Y, XRelative, YRelative;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlMouseButtonEvent
    {
        internal SdlEventType Type;
        internal uint Timestamp, WindowId, Which;
        internal byte Button, State, Clicks, Padding;
        internal int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlMouseWheelEvent
    {
        internal SdlEventType Type;
        internal uint Timestamp, WindowId, Which;
        internal int X, Y;
        internal uint Direction;
        internal float PreciseX, PreciseY;
        internal int MouseX, MouseY;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlControllerDeviceEvent
    {
        internal SdlEventType Type;
        internal uint Timestamp;
        internal int Which;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlTouchFingerEvent
    {
        internal SdlEventType Type;
        internal uint Timestamp;
        internal long TouchId, FingerId;
        internal float X, Y, DeltaX, DeltaY, Pressure;
        internal uint WindowId;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SdlSensorEventData
    {
        internal SdlEventType Type;
        internal uint Timestamp;
        internal int Which;
        internal fixed float Data[6];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlSensorEvent
    {
        internal SdlSensorEventData Sample;
        internal ulong TimestampUs;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct SdlSensorEventPacked4
    {
        internal SdlSensorEventData Sample;
        internal ulong TimestampUs;
    }
}
