namespace WindEngine.Input;

public enum GamepadRumble { None, SingleChannel, DualMotor }
[Flags]
public enum GamepadAxes { None = 0, LeftStick = 1, RightStick = 2, LeftTrigger = 4, RightTrigger = 8, All = 15 }

/// <summary>Null button or axis masks mean the host cannot enumerate the device's controls.</summary>
public readonly record struct GamepadCapabilities(bool IsConnected, string? Name, GamepadRumble Rumble,
    InputGamePadButtons? Buttons = null, GamepadAxes? Axes = null);

public enum GamepadDeadZone { None, IndependentAxes, Circular }

public readonly record struct StickDeadZone(GamepadDeadZone Mode, float Radius)
{
    internal InputPoint Apply(InputPoint stick)
    {
        if (Mode == GamepadDeadZone.None) return stick;
        if (!float.IsFinite(Radius) || Radius < 0 || Radius >= 1)
            throw new ArgumentOutOfRangeException(nameof(Radius), "The dead zone radius must be in [0, 1).");
        float radius = Radius;
        float Scale(float magnitude) => Math.Clamp((magnitude - radius) / (1 - radius), 0, 1);
        if (Mode == GamepadDeadZone.IndependentAxes)
            return new(BclCompat.CopySign(Scale(Math.Abs(stick.X)), stick.X), BclCompat.CopySign(Scale(Math.Abs(stick.Y)), stick.Y));
        if (Mode != GamepadDeadZone.Circular) throw new ArgumentOutOfRangeException(nameof(Mode));
        float length = MathF.Sqrt(stick.X * stick.X + stick.Y * stick.Y);
        if (length <= radius) return default;
        float scale = Scale(length) / length;
        return new(stick.X * scale, stick.Y * scale);
    }
}
