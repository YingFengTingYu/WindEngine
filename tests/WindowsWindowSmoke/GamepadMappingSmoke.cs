using WindEngine.Input;
using WindEngine.Platforms.Windows.Input;

internal static class GamepadMappingSmoke
{
    internal static void Check()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """
                { "Version": 1, "Profiles": { "usb": { "Name": "test", "Bindings": "a:b1,b:b0,leftx:a0,lefty:a1,", "Deadzone": 0.25 } } }
                """);
            var mappings = new WindowsGamepadMappings(path);
            var pad = new InputGamePadState(11, InputGamePadButtons.B, new(.2f, .7f)) { Type = InputGamePadType.PlayStation };
            var mapped = mappings.Apply("usb", pad);
            if (mappings.LoadError != null || mapped.DeviceId != 11 || mapped.Type != pad.Type ||
                mapped.Buttons != InputGamePadButtons.A || mapped.LeftStick.X != 0 || mapped.LeftStick.Y <= 0)
                throw new InvalidOperationException($"Invalid v1 gamepad profile: {mappings.LoadError} {mapped}");
            mappings.Save("copy", mappings.GetProfile("usb"));
            mappings.Reload();
            if (mappings.Apply("copy", pad) != mapped || mappings.Apply("other", pad) != pad)
                throw new InvalidOperationException("Saved gamepad mapping changed after reload.");
        }
        finally { File.Delete(path); }
    }
}
