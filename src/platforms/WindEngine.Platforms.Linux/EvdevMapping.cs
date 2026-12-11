using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Linux;

[StructLayout(LayoutKind.Sequential)]
internal struct EvdevAxis
{
    public int Value, Minimum, Maximum, Fuzz, Flat, Resolution;
    public readonly bool Present => Minimum < Maximum;
    public readonly float Trigger => Present ? (float)Math.Clamp((Value - (double)Minimum) / (Maximum - (double)Minimum), 0, 1) : 0;
    public readonly float Stick
    {
        get
        {
            if (!Present) return 0;
            double center = Math.Ceiling((Minimum + (double)Maximum) * 0.5);
            double distance = Value - center;
            if (distance == 0) return 0;
            double range = distance < 0 ? center - Minimum : Maximum - center;
            return range == 0 ? 0 : (float)Math.Clamp(distance / range, -1, 1);
        }
    }
}

internal static class EvdevMapping
{
    internal static ReadOnlySpan<int> UsedAxes => [0, 1, 2, 3, 4, 5, 16, 17, 18, 20];
    private const int South = 0x130, East = 0x131, North = 0x133, West = 0x134,
        TL = 0x136, TR = 0x137, TL2 = 0x138, TR2 = 0x139;
    private static readonly (int Key, InputGamePadButtons Button)[] Other =
    [
        (TL, InputGamePadButtons.LeftShoulder), (TR, InputGamePadButtons.RightShoulder),
        (0x13a, InputGamePadButtons.Back), (0x13b, InputGamePadButtons.Start),
        (0x13d, InputGamePadButtons.LeftStick), (0x13e, InputGamePadButtons.RightStick),
        (0x220, InputGamePadButtons.DPadUp), (0x221, InputGamePadButtons.DPadDown),
        (0x222, InputGamePadButtons.DPadLeft), (0x223, InputGamePadButtons.DPadRight)
    ];

    internal static bool Bit(ReadOnlySpan<byte> bits, int index) =>
        (uint)(index >> 3) < (uint)bits.Length && (bits[index >> 3] & (1 << (index & 7))) != 0;

    internal static bool IsGamepad(ReadOnlySpan<byte> keys, string name, ushort vendor, ushort product) =>
        Bit(keys, South) ||
        (GamepadButtonMapping.GetJoyConSide(name, vendor, product) == 1 && Bit(keys, TL) &&
         (Bit(keys, 0x220) || Bit(keys, 0x13d)));

    internal static InputGamePadButtons ReadButtons(ReadOnlySpan<byte> keys, ReadOnlySpan<byte> hats,
        string name, ushort vendor, ushort product)
    {
        InputGamePadButtons buttons = 0;
        foreach (var item in Other)
            if (Bit(keys, item.Key)) buttons |= item.Button;
        // xpad and Steam's kernel driver use the historical BTN_X/BTN_Y aliases.
        // hid-playstation and first-generation hid-nintendo report North/West positions.
        bool positional = vendor == 0x057e || GamepadButtonMapping.Classify(name, vendor, product) == InputGamePadType.PlayStation;
        bool nintendo = GamepadButtonMapping.IsNintendoLayout(name, vendor, product);
        bool switch2 = IsSwitch2(vendor, product);
        if (Bit(keys, South)) buttons |= InputGamePadButtons.A;
        if (Bit(keys, East)) buttons |= InputGamePadButtons.B;
        if (Bit(keys, positional ? West : North)) buttons |= InputGamePadButtons.X;
        if (Bit(keys, positional ? North : West)) buttons |= InputGamePadButtons.Y;
        if (Bit(hats, 16)) buttons |= InputGamePadButtons.DPadLeft | InputGamePadButtons.DPadRight;
        if (Bit(hats, 17)) buttons |= InputGamePadButtons.DPadUp | InputGamePadButtons.DPadDown;
        if (switch2) return GamepadButtonMapping.FromNintendoLabels(buttons);
        return GamepadButtonMapping.FromPositions(buttons, nintendo);
    }

    internal static GamepadAxes ReadAxes(ReadOnlySpan<byte> keys, ReadOnlySpan<byte> axes, string name, ushort vendor, ushort product)
    {
        GamepadAxes result = 0;
        if (Bit(axes, 0) || Bit(axes, 1)) result |= GamepadAxes.LeftStick;
        if (Bit(axes, 3) || Bit(axes, 4)) result |= GamepadAxes.RightStick;
        if (Bit(axes, 2) || Bit(axes, 18) || Bit(keys, TL2)) result |= GamepadAxes.LeftTrigger;
        if (Bit(axes, 5) || Bit(axes, 20) || Bit(keys, TR2)) result |= GamepadAxes.RightTrigger;
        int joyCon = GamepadButtonMapping.GetJoyConSide(name, vendor, product);
        if (joyCon != 0)
        {
            GamepadAxes stick = joyCon == 1 ? GamepadAxes.LeftStick : GamepadAxes.RightStick;
            GamepadAxes trigger = joyCon == 1 ? GamepadAxes.LeftTrigger : GamepadAxes.RightTrigger;
            result = ((result & stick) != 0 ? GamepadAxes.LeftStick : 0)
                | ((result & trigger) != 0 ? GamepadAxes.RightTrigger : 0)
                | (Bit(keys, joyCon == 1 ? TL : TR) ? GamepadAxes.LeftTrigger : 0);
        }
        return result;
    }

    internal static InputGamePadState Read(int id, ReadOnlySpan<byte> keys, ReadOnlySpan<EvdevAxis> axes,
        string name, ushort vendor, ushort product)
    {
        var buttons = ReadButtons(keys, default, name, vendor, product);
        if (axes[16].Value < 0) buttons |= InputGamePadButtons.DPadLeft;
        if (axes[16].Value > 0) buttons |= InputGamePadButtons.DPadRight;
        if (axes[17].Value < 0) buttons |= InputGamePadButtons.DPadUp;
        if (axes[17].Value > 0) buttons |= InputGamePadButtons.DPadDown;
        var state = new InputGamePadState(id, buttons, new(axes[0].Stick, -axes[1].Stick),
            Trigger(axes[2], axes[18], Bit(keys, TL2)), Trigger(axes[5], axes[20], Bit(keys, TR2)),
            new(axes[3].Stick, -axes[4].Stick))
        {
            Type = GamepadButtonMapping.Classify(name, vendor, product)
        };
        return MapJoyCon(state, keys, IsSwitch2(vendor, product));
    }

    internal static InputGamePadButtons CapableButtons(ReadOnlySpan<byte> keys, ReadOnlySpan<byte> hats,
        string name, ushort vendor, ushort product)
    {
        var state = new InputGamePadState(0, ReadButtons(keys, hats, name, vendor, product), default)
        {
            Type = GamepadButtonMapping.Classify(name, vendor, product)
        };
        return MapJoyCon(state, keys, IsSwitch2(vendor, product)).Buttons;
    }

    private static bool IsSwitch2(ushort vendor, ushort product) =>
        vendor == 0x057e && product is 0x2066 or 0x2067 or 0x2069;

    private static InputGamePadState MapJoyCon(InputGamePadState state, ReadOnlySpan<byte> keys, bool switch2) =>
        state.Type switch
        {
            InputGamePadType.JoyConLeft => GamepadButtonMapping.FromNintendoJoyCon(state, true,
                Bit(keys, switch2 ? 0x225 : TR), Bit(keys, switch2 ? 0x227 : TR2)),
            InputGamePadType.JoyConRight => GamepadButtonMapping.FromNintendoJoyCon(
                state with { Buttons = GamepadButtonMapping.FromNintendoLabels(state.Buttons) }, false,
                Bit(keys, switch2 ? 0x226 : TL), Bit(keys, switch2 ? 0x224 : TL2)),
            _ => state
        };

    private static float Trigger(EvdevAxis primary, EvdevAxis alternative, bool digital) =>
        primary.Present ? primary.Trigger : alternative.Present ? alternative.Trigger : digital ? 1 : 0;
}
