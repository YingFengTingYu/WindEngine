using WindEngine.Input;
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

/// <summary>Linux event codes, chosen once per device from its identity and capabilities.</summary>
internal sealed class EvdevMapping
{
    internal const int KeyBytes = 96, AxisCount = 64;
    private const int South = 0x130, East = 0x131, North = 0x133, West = 0x134,
        TL = 0x136, TR = 0x137, TL2 = 0x138, TR2 = 0x139,
        HatX = 16, HatY = 17, Gas = 9, Brake = 10;
    private static readonly InputGamePadButtons[] LogicalButtons =
    [
        InputGamePadButtons.A, InputGamePadButtons.B, InputGamePadButtons.X, InputGamePadButtons.Y,
        InputGamePadButtons.LeftShoulder, InputGamePadButtons.RightShoulder,
        InputGamePadButtons.Back, InputGamePadButtons.Start, InputGamePadButtons.LeftStick, InputGamePadButtons.RightStick,
        InputGamePadButtons.DPadUp, InputGamePadButtons.DPadDown, InputGamePadButtons.DPadLeft, InputGamePadButtons.DPadRight
    ];

    private readonly int[] buttonCodes;
    private readonly int rightX, rightY, triggerL, triggerR, digitalL, digitalR;
    private readonly bool nintendo, switch2;
    private readonly int joyConSide, railL, railR;
    private readonly InputGamePadType type;

    internal ReadOnlySpan<int> UsedAxes => usedAxes;
    private readonly int[] usedAxes;

    private EvdevMapping(string name, ushort vendor, ushort product, ReadOnlySpan<byte> keys, ReadOnlySpan<byte> axes,
        int[] buttons, int rx, int ry, int lt, int rt, int leftKey, int rightKey)
    {
        type = GamepadButtonMapping.Classify(name, vendor, product);
        nintendo = GamepadButtonMapping.IsNintendoLayout(name, vendor, product);
        switch2 = vendor == 0x057e && product is 0x2066 or 0x2067 or 0x2069;
        joyConSide = type == InputGamePadType.JoyConLeft ? 1 : type == InputGamePadType.JoyConRight ? 2 : 0;
        railL = joyConSide == 1 ? (switch2 ? 0x225 : TR) : (switch2 ? 0x226 : TL);
        railR = joyConSide == 1 ? (switch2 ? 0x227 : TR2) : (switch2 ? 0x224 : TL2);
        buttonCodes = buttons;
        rightX = rx;
        rightY = ry;
        triggerL = lt;
        triggerR = rt;
        digitalL = leftKey;
        digitalR = rightKey;
        List<int> used = [];
        ReadOnlySpan<int> selectedAxes = [0, 1, rightX, rightY, triggerL, triggerR, HatX, HatY];
        for (int i = 0; i < selectedAxes.Length; i++)
        {
            int axis = BclCompat.ReadAt(selectedAxes, i);
            if (Bit(axes, axis) && !used.Contains(axis)) used.Add(axis);
        }
        usedAxes = [.. used];
        HasHatX = Bit(axes, HatX);
        HasHatY = Bit(axes, HatY);
        CapableButtons = MapJoyCon(new InputGamePadState(0, ReadButtons(keys) |
            (HasHatX ? InputGamePadButtons.DPadLeft | InputGamePadButtons.DPadRight : 0) |
            (HasHatY ? InputGamePadButtons.DPadUp | InputGamePadButtons.DPadDown : 0), default) { Type = type }, keys).Buttons;

        GamepadAxes supported = (Bit(axes, 0) || Bit(axes, 1) ? GamepadAxes.LeftStick : 0)
            | (Bit(axes, rx) || Bit(axes, ry) ? GamepadAxes.RightStick : 0)
            | (Bit(axes, lt) || Bit(keys, leftKey) ? GamepadAxes.LeftTrigger : 0)
            | (Bit(axes, rt) || Bit(keys, rightKey) ? GamepadAxes.RightTrigger : 0);
        if (joyConSide != 0)
        {
            GamepadAxes stick = joyConSide == 1 ? GamepadAxes.LeftStick : GamepadAxes.RightStick;
            GamepadAxes trigger = joyConSide == 1 ? GamepadAxes.LeftTrigger : GamepadAxes.RightTrigger;
            supported = ((supported & stick) != 0 ? GamepadAxes.LeftStick : 0)
                | ((supported & trigger) != 0 ? GamepadAxes.RightTrigger : 0)
                | (Bit(keys, joyConSide == 1 ? TL : TR) ? GamepadAxes.LeftTrigger : 0);
        }
        CapableAxes = supported;
    }

    internal InputGamePadButtons CapableButtons { get; }
    internal GamepadAxes CapableAxes { get; }
    private bool HasHatX { get; }
    private bool HasHatY { get; }

    internal static bool Bit(ReadOnlySpan<byte> bits, int index) =>
        (uint)(index >> 3) < (uint)bits.Length && (BclCompat.ReadAt(bits, index >> 3) & (1 << (index & 7))) != 0;

    internal static EvdevMapping Create(string name, ushort bus, ushort vendor, ushort product, ushort version,
        ReadOnlySpan<byte> keys, ReadOnlySpan<byte> axes)
    {
        // SDL3 Linux mappings resolve joystick ordinals against evdev, not Windows DirectInput.
        // Keep only reviewed profiles here and guard them against unexpected kernel layouts.
        if (bus == 3 && vendor == 0x046d && product is 0xc216 or 0xc218 or 0xc219 &&
            Bit(axes, 0) && Bit(axes, 1) && Bit(axes, 2) && Bit(axes, 5) &&
            TryButtonOrdinals(keys, 12, out var logitech))
        {
            return new(name, vendor, product, keys, axes,
                [logitech[1], logitech[2], logitech[0], logitech[3], logitech[4], logitech[5],
                 logitech[8], logitech[9], logitech[10], logitech[11], 0x220, 0x221, 0x222, 0x223],
                2, 5, -1, -1, logitech[6], logitech[7]);
        }

        if (!Bit(keys, South) &&
            !(GamepadButtonMapping.GetJoyConSide(name, vendor, product) == 1 && Bit(keys, TL) &&
              (Bit(keys, 0x220) || Bit(keys, 0x13d)))) return null;

        // Sony hid-generic and older hid-sony expose a different order than hid-playstation,
        // which sets INPUT_ID.version bit 15. Match the reviewed old Linux SDL profiles.
        if (bus is 3 or 5 && vendor == 0x054c && (version & 0x8000) == 0 &&
            product is 0x05c4 or 0x09cc or 0x0ba0 or 0x0ce6 &&
            Bit(axes, 2) && Bit(axes, 3) && Bit(axes, 4) && Bit(axes, 5) &&
            Bit(keys, 0x132) && TryButtonOrdinals(keys, 12, out var sony))
        {
            return new(name, vendor, product, keys, axes,
                [sony[1], sony[2], sony[0], sony[3], sony[4], sony[5], sony[8], sony[9], sony[10], sony[11],
                 0x220, 0x221, 0x222, 0x223], 2, 5, 3, 4, sony[6], sony[7]);
        }

        // Early Xbox One S Bluetooth firmware exposes RX/RY as analog triggers.
        if (bus == 5 && vendor == 0x045e && product == 0x02fd && version == 0x0903 &&
            Bit(axes, 2) && Bit(axes, 3) && Bit(axes, 4) && Bit(axes, 5) &&
            TryButtonOrdinals(keys, 16, out var xbox))
        {
            return new(name, vendor, product, keys, axes,
                [xbox[0], xbox[1], xbox[3], xbox[4], xbox[6], xbox[7], xbox[15], xbox[11], xbox[13], xbox[14],
                 0x220, 0x221, 0x222, 0x223], 2, 3, 5, 4, -1, -1);
        }

        // xpad and Steam use the historical BTN_X/BTN_Y aliases. hid-playstation and
        // hid-nintendo use physical positions. Xbox and Xbox-emulated devices stay Xbox.
        var type = GamepadButtonMapping.Classify(name, vendor, product);
        bool xpad = type == InputGamePadType.Xbox &&
            (vendor == 0x045e || name.Contains("Xbox", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("XInput", StringComparison.OrdinalIgnoreCase));
        bool positional = !xpad && (vendor == 0x057e || type == InputGamePadType.PlayStation);
        int[] buttons = [South, East, positional ? West : North, positional ? North : West,
            TL, TR, 0x13a, 0x13b, 0x13d, 0x13e, 0x220, 0x221, 0x222, 0x223];
        bool happyDpad = xpad && !Bit(axes, HatX) && !Bit(axes, HatY) &&
            !Bit(keys, 0x220) && !Bit(keys, 0x221) && !Bit(keys, 0x222) && !Bit(keys, 0x223) &&
            Bit(keys, 0x2c0) && Bit(keys, 0x2c1) && Bit(keys, 0x2c2) && Bit(keys, 0x2c3);
        if (happyDpad)
        {
            buttons[10] = 0x2c2; buttons[11] = 0x2c3;
            buttons[12] = 0x2c0; buttons[13] = 0x2c1;
        }
        bool pedalTriggers = xpad && bus == 5 && Bit(axes, Brake) && Bit(axes, Gas) &&
            !Bit(axes, 2) && !Bit(axes, 5);
        return new(name, vendor, product, keys, axes, buttons, 3, 4,
            pedalTriggers ? Brake : Bit(axes, 2) ? 2 : 18,
            pedalTriggers ? Gas : Bit(axes, 5) ? 5 : 20, TL2, TR2);
    }

    private static bool TryButtonOrdinals(ReadOnlySpan<byte> keys, int count, out int[] result)
    {
        result = new int[count];
        int index = 0;
        // SDL's Linux evdev ordering: joystick/gamepad buttons first, then low key codes.
        for (int key = 0x120; key < KeyBytes * 8 && index < count; key++)
            if (Bit(keys, key)) result[index++] = key;
        for (int key = 0; key < 0x120 && index < count; key++)
            if (Bit(keys, key)) result[index++] = key;
        return index == count;
    }

    private InputGamePadButtons ReadButtons(ReadOnlySpan<byte> keys)
    {
        InputGamePadButtons buttons = 0;
        for (int i = 0; i < buttonCodes.Length; i++)
            if (Bit(keys, buttonCodes[i])) buttons |= LogicalButtons[i];
        return switch2 ? GamepadButtonMapping.FromNintendoLabels(buttons) : GamepadButtonMapping.FromPositions(buttons, nintendo);
    }

    internal InputGamePadState Read(int id, ReadOnlySpan<byte> keys, ReadOnlySpan<EvdevAxis> axes)
    {
        var buttons = ReadButtons(keys);
        if (HasHatX && BclCompat.ReadAt(axes, HatX).Value < 0) buttons |= InputGamePadButtons.DPadLeft;
        if (HasHatX && BclCompat.ReadAt(axes, HatX).Value > 0) buttons |= InputGamePadButtons.DPadRight;
        if (HasHatY && BclCompat.ReadAt(axes, HatY).Value < 0) buttons |= InputGamePadButtons.DPadUp;
        if (HasHatY && BclCompat.ReadAt(axes, HatY).Value > 0) buttons |= InputGamePadButtons.DPadDown;
        var state = new InputGamePadState(id, buttons, new(BclCompat.ReadAt(axes, 0).Stick, -BclCompat.ReadAt(axes, 1).Stick),
            Trigger(axes, triggerL, Bit(keys, digitalL)), Trigger(axes, triggerR, Bit(keys, digitalR)),
            new(BclCompat.ReadAt(axes, rightX).Stick, -BclCompat.ReadAt(axes, rightY).Stick)) { Type = type };
        return MapJoyCon(state, keys);
    }

    private InputGamePadState MapJoyCon(InputGamePadState state, ReadOnlySpan<byte> keys) => joyConSide switch
    {
        1 => GamepadButtonMapping.FromNintendoJoyCon(state, true, Bit(keys, railL), Bit(keys, railR)),
        2 => GamepadButtonMapping.FromNintendoJoyCon(
            state with { Buttons = GamepadButtonMapping.FromNintendoLabels(state.Buttons) }, false,
            Bit(keys, railL), Bit(keys, railR)),
        _ => state
    };

    private static float Trigger(ReadOnlySpan<EvdevAxis> axes, int axis, bool digital) =>
        axis >= 0 && BclCompat.ReadAt(axes, axis).Present ? BclCompat.ReadAt(axes, axis).Trigger : digital ? 1 : 0;
}
