global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Threading;
global using System.Threading.Tasks;
global using Vita;
global using static Vita.Native;

using SensorVector = System.Numerics.Vector3;
using SensorQuaternion = System.Numerics.Quaternion;
using WindEngine.Input;
using static Vita.SceCtrlButtons;
using Buttons = WindEngine.Input.InputGamePadButtons;

namespace WindEngine.Platforms.Vita;

/// <summary>Native external controller battery levels, distinct from the console's percentage.</summary>
public enum VitaControllerBattery : byte
{
    Empty, Level1, Level2, Level3, Level4, Level5, Charging = 0xee, Charged = 0xef
}

/// <summary>Acceleration in m/s² and native angular velocity and attitude in device coordinates.</summary>
public readonly record struct VitaMotionSample(SensorVector Acceleration, SensorVector AngularVelocity, SensorQuaternion? Orientation);

internal sealed unsafe class VitaInput : IInputSource, IUiGamepadMapping, IDisposable
{
    private sealed class Panel : IDisposable
    {
        private readonly uint port;
        private readonly SceTouchPanelInfo info;
        private readonly SceTouchSamplingState previous;
        private readonly Dictionary<int, InputPoint> contacts = new();
        private readonly HashSet<int> seen = new();
        internal readonly List<InputTouch> Events = new(16);
        internal readonly bool Enabled;
        private bool ignoreContacts;
        private readonly bool forceEnabled;
        private readonly Dictionary<int, float> forces = new(8);
        internal float? Force(int id) => forces.TryGetValue(id, out float force) ? force : null;

        internal void SuppressUntilReleased()
        {
            Events.Clear();
            if (forceEnabled) forces.Clear();
            contacts.Clear();
            ignoreContacts = true;
        }

        internal Panel(uint port, bool enable, bool force)
        {
            this.port = port;
            SceTouchPanelInfo panel;
            SceTouchSamplingState state;
            if (!enable || sceTouchGetPanelInfo(port, &panel) < 0 ||
                panel.maxAaX <= panel.minAaX || panel.maxAaY <= panel.minAaY ||
                sceTouchGetSamplingState(port, &state) < 0) return;
            info = panel;
            previous = state;
            Enabled = sceTouchSetSamplingState(port, SceTouchSamplingState.SCE_TOUCH_SAMPLING_STATE_START) >= 0;
            forceEnabled = Enabled && force && info.maxForce > info.minForce && sceTouchEnableTouchForce(port) >= 0;
        }

        internal void Update(bool active)
        {
            Events.Clear();
            if (forceEnabled) forces.Clear();
            if (!Enabled) return;
            if (!active)
            {
                if (contacts.Count != 0) Events.Add(new(0, default, default, false, InputTouchState.CanceledAll));
                contacts.Clear();
                return;
            }
            SceTouchData data;
            if (sceTouchPeek(port, &data, 1) <= 0) return;
            if (ignoreContacts)
            {
                if (data.reportNum != 0) return;
                ignoreContacts = false;
            }
            seen.Clear();
            for (int i = 0; i < Math.Min(data.reportNum, 8u); i++)
            {
                var point = data.report[i];
                if (!seen.Add(point.id)) continue;
                if (forceEnabled) forces[point.id] = ScaleForce(point.force, info.minForce, info.maxForce);
                var position = new InputPoint(
                    Math.Clamp((point.x - info.minAaX) * 960f / (info.maxAaX + 1 - info.minAaX), 0, 959),
                    Math.Clamp((point.y - info.minAaY) * 544f / (info.maxAaY + 1 - info.minAaY), 0, 543));
                bool held = contacts.TryGetValue(point.id, out var last);
                Events.Add(new(point.id, position, last, held, held ? InputTouchState.Moved : InputTouchState.Pressed));
                contacts[point.id] = position;
            }
            foreach (var pair in contacts)
                if (!seen.Contains(pair.Key))
                    Events.Add(new(pair.Key, pair.Value, pair.Value, true, InputTouchState.Released));
            foreach (var e in Events)
                if (e.State == InputTouchState.Released) contacts.Remove(e.Id);
        }

        public void Dispose()
        {
            if (forceEnabled) sceTouchDisableTouchForce(port);
            if (Enabled) sceTouchSetSamplingState(port, previous);
        }
    }

    private readonly Panel front, rear;
    private readonly bool motion, restoreMode;
    private readonly SceCtrlPadInputMode initialMode;
    private InputGamePadFrame frame;
    private GravityFilter gravity;
    private readonly bool reportMotion, reportGravity;
    internal VitaMotionSample? Motion { get; private set; }
    internal float? TouchForce(int id, bool back) => (back ? rear : front).Force(id);
    internal static float ScaleForce(int sample, int min, int max) =>
        Math.Clamp((sample - min) / (float)(max - min), 0, 1);
    private readonly SceCtrlExternalInputMode[] devices = new SceCtrlExternalInputMode[4];
    private readonly bool[] motors = new bool[4];
    internal bool CircleConfirms { get; set; }

    public InputGamePadState ForNavigation(InputGamePadState state) => MapNavigation(state, CircleConfirms);

    internal static InputGamePadState MapNavigation(InputGamePadState state, bool circle)
    {
        if (!circle) return state;
        var pair = state.Buttons & (Buttons.A | Buttons.B);
        return pair is Buttons.A or Buttons.B
            ? state with { Buttons = state.Buttons ^ (Buttons.A | Buttons.B) }
            : state;
    }
    private readonly long[] stops = new long[4];
    private readonly int[] ports = new int[4];
    private readonly bool[] suppressed = new bool[4];

    internal VitaHid Hid { get; }
    internal VitaInput(VitaHostOptions options)
    {
        reportGravity = options.EnableGravity;
        reportMotion = options.EnableMotion;
        if (options.EnableExternalHid) Hid = new();
        SceCtrlPadInputMode mode;
        restoreMode = sceCtrlGetSamplingMode(&mode) >= 0;
        initialMode = mode;
        sceCtrlSetSamplingMode(SceCtrlPadInputMode.SCE_CTRL_MODE_ANALOG);
        front = new((uint)SceTouchPortType.SCE_TOUCH_PORT_FRONT, true, options.EnableTouchForce);
        rear = new((uint)SceTouchPortType.SCE_TOUCH_PORT_BACK, options.EnableRearTouch, options.EnableTouchForce);
        motion = (reportGravity || reportMotion) && sceMotionStartSampling() >= 0;
    }

    public int? MaximumTouchCount => front.Enabled ? 6 : 0;
    public InputKeyboardState GetKeyboardState() => Hid?.Keyboard ?? InputKeyboardState.Empty;
    public InputMouseState GetMouseState() => Hid?.Mouse ?? new(new(-1, -1), default, default, 0);
    public bool TryDequeueMouseState(out InputMouseState sample)
    {
        sample = default;
        return Hid != null && Hid.TryDequeue(out sample);
    }
    public void DiscardPendingInput() => Hid?.Discard();
    public InputGamePadFrame GetGamePads() => frame;
    public IReadOnlyList<InputTouch> GetTouchState() => front.Events;
    internal IReadOnlyList<InputTouch> RearTouches => rear.Events;
    public SensorVector? GetGravity() => gravity.Value;
    public bool SupportsGamepadVibration => Array.IndexOf(motors, true) >= 0;
    public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state) =>
        state.IsConnected && (uint)state.DeviceId < 4 ? Describe(devices[state.DeviceId]) : default;

    internal static GamepadCapabilities Describe(SceCtrlExternalInputMode kind)
    {
        const Buttons buttons = Buttons.DPadUp | Buttons.DPadDown | Buttons.DPadLeft | Buttons.DPadRight |
            Buttons.Start | Buttons.Back | Buttons.LeftShoulder | Buttons.RightShoulder |
            Buttons.A | Buttons.B | Buttons.X | Buttons.Y;
        string name = kind switch
        {
            SceCtrlExternalInputMode.SCE_CTRL_TYPE_DS3 => "DUALSHOCK 3",
            SceCtrlExternalInputMode.SCE_CTRL_TYPE_DS4 => "DUALSHOCK 4",
            _ => null
        };
        return name == null
            ? new(true, "PS Vita", GamepadRumble.None, buttons, GamepadAxes.LeftStick | GamepadAxes.RightStick)
            : new(true, name, GamepadRumble.DualMotor, buttons | Buttons.LeftStick | Buttons.RightStick, GamepadAxes.All);
    }

    internal VitaControllerBattery? Battery(int slot)
    {
        if ((uint)slot >= 4 || !frame[slot].IsConnected || !motors[slot]) return null;
        byte value = 0xff;
        return sceCtrlGetBatteryInfo(ports[slot], &value) >= 0 ? DecodeBattery(value) : null;
    }

    internal static VitaControllerBattery? DecodeBattery(byte raw) => raw switch
    {
        <= 5 => (VitaControllerBattery)raw,
        0xee => VitaControllerBattery.Charging,
        0xef => VitaControllerBattery.Charged,
        _ => null
    };

    public bool SetGamepadVibration(int deviceId, float leftMotor, float rightMotor, TimeSpan duration)
    {
        if ((uint)deviceId >= 4 || !motors[deviceId]) return false;
        static byte Level(float value) => (byte)(Math.Clamp(value, 0f, 1f) * 255);
        SceCtrlActuator actuator = default;
        if (duration > TimeSpan.Zero)
        {
            actuator.large = Level(leftMotor);
            actuator.small = Level(rightMotor);
        }
        if (sceCtrlSetActuator(ports[deviceId], &actuator) < 0) return false;
        stops[deviceId] = duration > TimeSpan.Zero ? Environment.TickCount64 + (long)duration.TotalMilliseconds : 0;
        return true;
    }

    private static InputPoint Stick(byte x, byte y)
    {
        var v = new System.Numerics.Vector2((x - 127.5f) / 127.5f, (127.5f - y) / 127.5f);
        float magnitude = v.Length();
        return magnitude <= .14f ? default : new InputPoint(v * (Math.Min(1, (magnitude - .14f) / .86f) / magnitude));
    }

    internal void SuppressUntilReleased()
    {
        Array.Fill(suppressed, true);
        frame = default;
        front.SuppressUntilReleased();
        rear.SuppressUntilReleased();
        Hid?.Discard();
        StopVibration();
    }

    internal static InputGamePadState Filter(InputGamePadState state, ref bool blocked)
    {
        if (!blocked || !state.IsConnected) return state;
        if (state.Buttons == 0 && state.LeftStick == default && state.RightStick == default &&
            state.LeftTrigger <= .05f && state.RightTrigger <= .05f)
        {
            blocked = false;
            return state;
        }
        return new InputGamePadState(state.DeviceId, 0, default) { Type = state.Type };
    }

    private static InputGamePadState ReadPad(int slot, int port, bool external)
    {
        SceCtrlData data;
        int n = external ? sceCtrlPeekBufferPositive2(port, &data, 1) : sceCtrlPeekBufferPositive(port, &data, 1);
        if (n <= 0) return default;
        return DecodePad(slot, data, external);
    }

    internal static InputGamePadState DecodePad(int slot, SceCtrlData data, bool external)
    {
        SceCtrlButtons raw = (SceCtrlButtons)data.Buttons;
        Buttons buttons = 0;
        void Map(SceCtrlButtons mask, Buttons value) { if ((raw & mask) != 0) buttons |= value; }
        Map(SCE_CTRL_UP, Buttons.DPadUp); Map(SCE_CTRL_DOWN, Buttons.DPadDown);
        Map(SCE_CTRL_LEFT, Buttons.DPadLeft); Map(SCE_CTRL_RIGHT, Buttons.DPadRight);
        Map(SCE_CTRL_START, Buttons.Start); Map(SCE_CTRL_SELECT, Buttons.Back);
        Map(SCE_CTRL_CROSS, Buttons.A); Map(SCE_CTRL_CIRCLE, Buttons.B);
        Map(SCE_CTRL_SQUARE, Buttons.X); Map(SCE_CTRL_TRIANGLE, Buttons.Y);
        Map(external ? SCE_CTRL_L1 : SCE_CTRL_LTRIGGER, Buttons.LeftShoulder);
        Map(external ? SCE_CTRL_R1 : SCE_CTRL_RTRIGGER, Buttons.RightShoulder);
        Map(SCE_CTRL_L3, Buttons.LeftStick); Map(SCE_CTRL_R3, Buttons.RightStick);
        return new(slot, buttons, Stick(data.lx, data.ly), external ? data.lt / 255f : 0,
            external ? data.rt / 255f : 0, Stick(data.rx, data.ry)) { Type = InputGamePadType.PlayStation };
    }

    internal void Update(bool active)
    {
        Hid?.Update(active);
        front.Update(active);
        rear.Update(active);
        if (motion) UpdateMotion(active);
        SceCtrlPortInfo info = default;
        bool known = active && sceCtrlGetControllerPortInfo(&info) >= 0;
        frame = default;
        for (int i = 0; i < 4; i++)
        {
            var kind = known ? (SceCtrlExternalInputMode)info.port[i + 1] : 0;
            bool external = kind is SceCtrlExternalInputMode.SCE_CTRL_TYPE_DS3 or SceCtrlExternalInputMode.SCE_CTRL_TYPE_DS4;
            if (stops[i] != 0 && (!external || Environment.TickCount64 >= stops[i]))
                SetGamepadVibration(i, 0, 0, TimeSpan.Zero);
            devices[i] = kind;
            motors[i] = external;
            ports[i] = external ? i + 1 : 0;
            if (active && (i == 0 || external))
                frame[i] = Filter(ReadPad(i, ports[i], external), ref suppressed[i]);
        }
    }

    private void UpdateMotion(bool active)
    {
        Motion = null;
        SceMotionSensorState sensor = default;
        if (!active || sceMotionGetSensorState(&sensor, 1) < 0)
        {
            gravity = default;
            return;
        }
        var a = sensor.accelerometer;
        var acceleration = new SensorVector(a.x, a.y, a.z) * InputDispatcher.StandardGravity;
        if (reportGravity) gravity.Update(acceleration, Environment.TickCount64 / 1000d, fused: false);
        if (!reportMotion) return;
        var g = sensor.gyro;
        var velocity = new SensorVector(g.x, g.y, g.z);
        if (!float.IsFinite(acceleration.LengthSquared()) || !float.IsFinite(velocity.LengthSquared())) return;
        SceMotionState state = default;
        SensorQuaternion? orientation = sceMotionGetState(&state) >= 0 ? Orientation(state.deviceQuat) : null;
        Motion = new(acceleration, velocity, orientation);
    }

    internal static SensorQuaternion? Orientation(SceFQuaternion value)
    {
        var q = new SensorQuaternion(value.x, value.y, value.z, value.w);
        float length = q.LengthSquared();
        return float.IsFinite(length) && length > 1e-8f ? SensorQuaternion.Normalize(q) : null;
    }

    private void StopVibration()
    {
        for (int i = 0; i < stops.Length; i++)
            if (stops[i] != 0) SetGamepadVibration(i, 0, 0, TimeSpan.Zero);
    }

    public void Dispose()
    {
        StopVibration();
        rear.Dispose();
        front.Dispose();
        if (motion) sceMotionStopSampling();
        if (restoreMode) sceCtrlSetSamplingMode(initialMode);
    }
}
