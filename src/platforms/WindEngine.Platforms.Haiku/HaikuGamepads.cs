using System.Runtime.InteropServices;
using System.Text;
using WindEngine.Input;

namespace WindEngine.Platforms.Haiku;

/// <summary>The name and port supplied by Haiku's joystick driver, plus its raw control counts.</summary>
public readonly record struct HaikuGamepadDevice(string Name, string Port, int AxisCount, int ButtonCount, int HatCount);

/// <summary>Override raw controller indexing when the platform's generic joystick layout differs.
/// Button and axis indices are zero-based. Use -1 for absent controls.</summary>
public sealed record HaikuGamepadMapping
{
    public InputGamePadType DisplayType { get; init; } = InputGamePadType.Xbox;
    public int LeftX { get; init; } = 0;
    public int LeftY { get; init; } = 1;
    public int RightX { get; init; } = -1;
    public int RightY { get; init; } = -1;
    public bool InvertLeftX { get; init; }
    public bool InvertLeftY { get; init; } = true;
    public bool InvertRightX { get; init; }
    public bool InvertRightY { get; init; } = true;
    public int LeftTriggerAxis { get; init; } = -1;
    public int RightTriggerAxis { get; init; } = -1;
    public short LeftTriggerRest { get; init; } = short.MinValue;
    public short LeftTriggerPressed { get; init; } = short.MaxValue;
    public short RightTriggerRest { get; init; } = short.MinValue;
    public short RightTriggerPressed { get; init; } = short.MaxValue;
    public int LeftTriggerButton { get; init; } = -1;
    public int RightTriggerButton { get; init; } = -1;
    public int DirectionHat { get; init; } = 0;
    public int UpButton { get; init; } = -1;
    public int DownButton { get; init; } = -1;
    public int LeftButton { get; init; } = -1;
    public int RightButton { get; init; } = -1;
    public int AButton { get; init; } = 0;
    public int BButton { get; init; } = 1;
    public int XButton { get; init; } = 2;
    public int YButton { get; init; } = 3;
    public int LeftShoulderButton { get; init; } = 4;
    public int RightShoulderButton { get; init; } = 5;
    public int BackButton { get; init; } = 6;
    public int StartButton { get; init; } = 7;
    public int LeftStickButton { get; init; } = 8;
    public int RightStickButton { get; init; } = 9;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct HaikuJoystick
{
    internal int Id, AxisCount, HatCount, ButtonCount;
    internal uint Buttons;
    internal fixed short Axes[64];
    internal fixed byte Hats[32];
    internal fixed byte Port[128], Name[128];
}

internal sealed unsafe class HaikuGamepads(HaikuNative native, Func<HaikuGamepadDevice, HaikuGamepadMapping> map)
{
    private sealed record Device(HaikuGamepadMapping Mapping, GamepadCapabilities Capabilities);
    private static readonly HaikuGamepadMapping Generic = new();
    private readonly Dictionary<int, Device> devices = [];
    private readonly List<int> disconnected = new(InputGamePadFrame.Capacity);

    internal InputGamePadFrame Poll()
    {
        if (native.ReadJoysticks == null) return default;
        HaikuJoystick* snapshots = stackalloc HaikuJoystick[InputGamePadFrame.Capacity];
        int count = Math.Clamp(native.ReadJoysticks(snapshots, InputGamePadFrame.Capacity), 0, InputGamePadFrame.Capacity);
        InputGamePadFrame result = default;
        for (int i = 0; i < count; i++)
        {
            HaikuJoystick* s = &snapshots[i];
            if (!devices.TryGetValue(s->Id, out var device))
            {
                var info = new HaikuGamepadDevice(Decode(s->Name), Decode(s->Port), s->AxisCount, s->ButtonCount, s->HatCount);
                var mapping = map?.Invoke(info) ?? Generic;
                device = new(mapping, Describe(info, mapping));
                devices.Add(s->Id, device);
            }
            result.SetSlot(i, ToState(s, device.Mapping));
        }

        foreach (int id in devices.Keys)
            if (!Contains(snapshots, count, id)) disconnected.Add(id);
        foreach (int id in disconnected) devices.Remove(id);
        disconnected.Clear();
        return result;
    }

    internal GamepadCapabilities GetCapabilities(InputGamePadState state) =>
        state.IsConnected && devices.TryGetValue(state.DeviceId, out var device) ? device.Capabilities : default;

    internal static InputGamePadState ToState(HaikuJoystick* s, HaikuGamepadMapping m)
    {
        uint mask = s->Buttons;
        int buttonsAvailable = Math.Clamp(s->ButtonCount, 0, 32);
        bool Pressed(int index) => HasButton(index, buttonsAvailable) && (mask & (1u << index)) != 0;
        int hatCount = Math.Clamp(s->HatCount, 0, 32);
        var directions = (uint)m.DirectionHat < (uint)hatCount ? MapHat(s->Hats[m.DirectionHat]) : 0;
        var buttons = directions | MapButtons(m, mask, buttonsAvailable);
        return new(s->Id, buttons, new(Axis(s, m.LeftX, m.InvertLeftX), Axis(s, m.LeftY, m.InvertLeftY)),
            Pressed(m.LeftTriggerButton) ? 1f : Trigger(s, m.LeftTriggerAxis, m.LeftTriggerRest, m.LeftTriggerPressed),
            Pressed(m.RightTriggerButton) ? 1f : Trigger(s, m.RightTriggerAxis, m.RightTriggerRest, m.RightTriggerPressed),
            new(Axis(s, m.RightX, m.InvertRightX), Axis(s, m.RightY, m.InvertRightY))) { Type = m.DisplayType };
    }

    internal static GamepadCapabilities Describe(HaikuGamepadDevice device, HaikuGamepadMapping m)
    {
        int count = Math.Clamp(device.ButtonCount, 0, 32);
        bool HasAxis(int i) => (uint)i < (uint)Math.Clamp(device.AxisCount, 0, 64);
        GamepadAxes axes = 0;
        if (HasAxis(m.LeftX) || HasAxis(m.LeftY)) axes |= GamepadAxes.LeftStick;
        if (HasAxis(m.RightX) || HasAxis(m.RightY)) axes |= GamepadAxes.RightStick;
        if ((HasAxis(m.LeftTriggerAxis) && m.LeftTriggerRest != m.LeftTriggerPressed)
            || HasButton(m.LeftTriggerButton, count)) axes |= GamepadAxes.LeftTrigger;
        if ((HasAxis(m.RightTriggerAxis) && m.RightTriggerRest != m.RightTriggerPressed)
            || HasButton(m.RightTriggerButton, count)) axes |= GamepadAxes.RightTrigger;
        var buttons = MapButtons(m, uint.MaxValue, count);
        if ((uint)m.DirectionHat < (uint)Math.Clamp(device.HatCount, 0, 32))
            buttons |= InputGamePadButtons.DPadUp | InputGamePadButtons.DPadDown
                | InputGamePadButtons.DPadLeft | InputGamePadButtons.DPadRight;
        return new(true, device.Name, GamepadRumble.None, buttons, axes);
    }

    private static bool HasButton(int index, int count) => (uint)index < (uint)count;

    private static InputGamePadButtons MapButtons(HaikuGamepadMapping m, uint mask, int count)
    {
        InputGamePadButtons Map(int index, InputGamePadButtons flag) =>
            HasButton(index, count) && (mask & (1u << index)) != 0 ? flag : 0;
        return Map(m.UpButton, InputGamePadButtons.DPadUp) | Map(m.DownButton, InputGamePadButtons.DPadDown)
            | Map(m.LeftButton, InputGamePadButtons.DPadLeft) | Map(m.RightButton, InputGamePadButtons.DPadRight)
            | Map(m.AButton, InputGamePadButtons.A) | Map(m.BButton, InputGamePadButtons.B)
            | Map(m.XButton, InputGamePadButtons.X) | Map(m.YButton, InputGamePadButtons.Y)
            | Map(m.LeftShoulderButton, InputGamePadButtons.LeftShoulder) | Map(m.RightShoulderButton, InputGamePadButtons.RightShoulder)
            | Map(m.BackButton, InputGamePadButtons.Back) | Map(m.StartButton, InputGamePadButtons.Start)
            | Map(m.LeftStickButton, InputGamePadButtons.LeftStick) | Map(m.RightStickButton, InputGamePadButtons.RightStick);
    }

    private static bool HasAxis(HaikuJoystick* s, int i) => (uint)i < (uint)Math.Clamp(s->AxisCount, 0, 64);

    private static float Axis(HaikuJoystick* s, int i, bool invert)
    {
        if (!HasAxis(s, i)) return 0;
        int value = s->Axes[i];
        return (invert ? -value : value) / (value < 0 ? 32768f : 32767f);
    }

    private static float Trigger(HaikuJoystick* s, int i, short rest, short pressed) =>
        HasAxis(s, i) && rest != pressed ? Math.Clamp((s->Axes[i] - rest) / (float)(pressed - rest), 0, 1) : 0;

    private static InputGamePadButtons MapHat(byte value) => value switch
    {
        1 => InputGamePadButtons.DPadUp,
        2 => InputGamePadButtons.DPadUp | InputGamePadButtons.DPadRight,
        3 => InputGamePadButtons.DPadRight,
        4 => InputGamePadButtons.DPadRight | InputGamePadButtons.DPadDown,
        5 => InputGamePadButtons.DPadDown,
        6 => InputGamePadButtons.DPadDown | InputGamePadButtons.DPadLeft,
        7 => InputGamePadButtons.DPadLeft,
        8 => InputGamePadButtons.DPadLeft | InputGamePadButtons.DPadUp,
        _ => InputGamePadButtons.None
    };

    private static bool Contains(HaikuJoystick* snapshots, int count, int id)
    {
        for (int i = 0; i < count; i++) if (snapshots[i].Id == id) return true;
        return false;
    }

    private static string Decode(byte* utf8)
    {
        var bytes = new ReadOnlySpan<byte>(utf8, 128);
        int end = bytes.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end >= 0 ? bytes[..end] : bytes);
    }
}
