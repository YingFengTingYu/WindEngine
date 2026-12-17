using System.Numerics;
using static Libnx.Nx;
using NX = Libnx;

namespace WindEngine.Platforms.Switch.Homebrew;

internal static unsafe partial class SwitchNative
{
    private static readonly NX.PadState[] pads = new NX.PadState[4];
    private static NX.PadState handheld;
    private static NX.HidSixAxisSensorHandle sensor;
    private static bool sensorStarted;
    private static ulong? previousMouse;
    private static int wheel, horizontalWheel;
    private static int previousKeys;
    internal static bool Diagnostics { get; private set; }

    internal static void InitializeInput()
    {
        Diagnostics = File.Exists("diagnostics.flag");
        previousKeys = -1;
        wheel = horizontalWheel = 0;
        padConfigureInput(4, HidNpadStyleSet_NpadStandard);
        fixed (NX.PadState* pad = &handheld) padInitialize(pad, HidNpadIdType_Handheld);
        fixed (NX.PadState* players = pads)
            for (int i = 0; i < pads.Length; i++) padInitialize(players + i, HidNpadIdType_No1 + (uint)i);
        hidInitializeTouchScreen();
        hidInitializeKeyboard();
        hidInitializeMouse();
        StartRumble();
    }

    internal static void ResetInput()
    {
        ReadGravity(false);
        StopMotors();
        // Do not replay wheel events that happened inside a system applet.
        previousMouse = null;
    }

    internal static void ShutdownInput()
    {
        ResetInput();
        StopRumble();
    }

    internal static int Poll(out InputSnapshot snapshot, out int active)
    {
        snapshot = default;
        active = 0;
        if (appletMainLoop() == 0) return 0;
        active = (uint)appletGetFocusState() == AppletFocusState_InFocus ? 1 : 0;
        PollAdditional(out snapshot, active, 0);
        PollMouse(ref snapshot, active != 0);
        if (active == 0) return 1;

        NX.HidTouchScreenState touch;
        if (hidGetTouchScreenStates(&touch, 1) != 0)
        {
            snapshot.TouchCount = Math.Clamp(touch.count, 0, 16);
            for (int i = 0; i < snapshot.TouchCount; i++)
            {
                snapshot.Touches[3 * i] = (int)touch.touches[i].finger_id;
                snapshot.Touches[3 * i + 1] = (int)touch.touches[i].x;
                snapshot.Touches[3 * i + 2] = (int)touch.touches[i].y;
            }
        }
        NX.HidKeyboardState keyboard;
        if (hidGetKeyboardStates(&keyboard, 1) != 0)
        {
            snapshot.KeyboardSamplingNumber = keyboard.sampling_number;
            snapshot.KeyboardModifiers = keyboard.modifiers;
            int keys = 0;
            for (int i = 0; i < 4; i++)
            {
                snapshot.KeyboardKeys[i] = keyboard.keys[i];
                if (Diagnostics) keys += BitOperations.PopCount(keyboard.keys[i]);
            }
            if (Diagnostics && previousKeys != keys)
            {
                Console.WriteLine($"[WIND-NX] keyboard.active_keys={keys}");
                previousKeys = keys;
            }
        }
        return 1;
    }

    internal static void PollAdditional(out InputSnapshot snapshot, int active, int slot)
    {
        snapshot = default;
        fixed (NX.PadState* player = &pads[slot], portable = &handheld)
        {
            padUpdate(player);
            if (slot == 0) padUpdate(portable);
            // Never combine two controllers and send feedback to just one of them.
            var pad = slot == 0 && padIsConnected(player) == 0 ? portable : player;
            bool connected = padIsConnected(pad) != 0;
            int id = pad == portable ? (int)HidNpadIdType_Handheld : (int)HidNpadIdType_No1 + slot;
            uint style = connected ? padGetStyleSet(pad) : 0;
            UpdateMotorDevice(slot, id, active != 0 ? style : 0);
            if (active == 0 || !connected) return;
            snapshot.Connected = 1;
            snapshot.DeviceId = id;
            snapshot.ControllerStyle = style;
            snapshot.Buttons = padGetButtons(pad);
            var left = padGetStickPos(pad, 0);
            var right = padGetStickPos(pad, 1);
            snapshot.LeftX = left.x;
            snapshot.LeftY = left.y;
            snapshot.RightX = right.x;
            snapshot.RightY = right.y;
        }
    }

    private static void PollMouse(ref InputSnapshot snapshot, bool active)
    {
        NX.HidMouseState* history = stackalloc NX.HidMouseState[17];
        int count = (int)hidGetMouseStates(history, 17);
        if (count == 0) previousMouse = null;
        else
        {
            snapshot.MouseSamplingNumber = history->sampling_number;
            snapshot.MouseConnected = (history->attributes & HidMouseAttribute_IsConnected) != 0 ? 1 : 0;
            if (active && snapshot.MouseConnected != 0)
            {
                snapshot.MouseX = history->x;
                snapshot.MouseY = history->y;
                snapshot.MouseButtons = history->buttons;
                if (previousMouse is ulong last)
                {
                    for (int i = 0; i < count && history[i].sampling_number > last; i++)
                    {
                        horizontalWheel += history[i].wheel_delta_x * 120;
                        wheel += history[i].wheel_delta_y * 120;
                    }
                }
            }
            previousMouse = history->sampling_number;
        }
        snapshot.MouseWheelValue = wheel;
        snapshot.HorizontalMouseWheelValue = horizontalWheel;
    }

    internal static (System.Numerics.Vector3 Acceleration, ulong Sample)? ReadGravity(bool active)
    {
        fixed (NX.PadState* pad = &handheld)
        {
            if (!active || (uint)appletGetOperationMode() != AppletOperationMode_Handheld ||
                padIsConnected(pad) == 0 || (padGetStyleSet(pad) & HidNpadStyleTag_NpadHandheld) == 0)
            {
                if (sensorStarted) hidStopSixAxisSensor(sensor);
                sensorStarted = false;
                return null;
            }
        }
        if (!sensorStarted)
        {
            NX.HidSixAxisSensorHandle handle;
            if (hidGetSixAxisSensorHandles(&handle, 1, (NX.HidNpadIdType)HidNpadIdType_Handheld,
                    (NX.HidNpadStyleTag)HidNpadStyleTag_NpadHandheld) != 0 || hidStartSixAxisSensor(handle) != 0)
                return null;
            sensor = handle;
            sensorStarted = true;
        }
        NX.HidSixAxisSensorState state;
        if (hidGetSixAxisSensorStates(sensor, &state, 1) == 0 ||
            (state.attributes & HidSixAxisSensorAttribute_IsConnected) == 0) return null;
        return (new System.Numerics.Vector3(state.acceleration.x, state.acceleration.y, state.acceleration.z), state.sampling_number);
    }
}
