using System;
using System.Runtime.InteropServices;
using WindEngine.Input;
using WindEngine.Platforms.PS4;
using Buttons = WindEngine.Input.InputGamePadButtons;
using Sample = OpenOrbis.OrbisPadData;

internal static unsafe class PadChecks
{
    private static bool VerifyMapping()
    {
        Sample sample = default;
        if (sizeof(Sample) != 120 || PS4InputSource.Decode(17, sample).IsConnected) return false;
        byte* bytes = (byte*)&sample;
        bytes[76] = 1;
        bytes[4] = 0;   bytes[5] = 255;
        bytes[6] = 255; bytes[7] = 0;
        bytes[8] = 51;  bytes[9] = 255;
        InputGamePadState state = PS4InputSource.Decode(17, sample);
        if (!state.IsConnected || state.IsKeyboard || state.DeviceId != 17 ||
            state.Type != InputGamePadType.PlayStation ||
            state.LeftStick != new InputPoint(-1, -1) || state.RightStick != new InputPoint(1, 1) ||
            state.LeftTrigger != .2f || state.RightTrigger != 1f) return false;
        bytes[4] = bytes[7] = 127;
        bytes[5] = bytes[6] = 128;
        state = PS4InputSource.Decode(17, sample);
        if (state.LeftStick != default || state.RightStick != default) return false;
        ReadOnlySpan<Buttons> expected =
        [
            Buttons.None, Buttons.LeftStick, Buttons.RightStick, Buttons.Start,
            Buttons.DPadUp, Buttons.DPadRight, Buttons.DPadDown, Buttons.DPadLeft,
            Buttons.None, Buttons.None, Buttons.LeftShoulder, Buttons.RightShoulder,
            Buttons.Y, Buttons.B, Buttons.A, Buttons.X,
            Buttons.None, Buttons.None, Buttons.None, Buttons.None, Buttons.Back
        ];
        for (int bit = 0; bit < expected.Length; ++bit)
        {
            *(uint*)bytes = 1u << bit;
            if (PS4InputSource.Decode(17, sample).Buttons != expected[bit]) return false;
        }
        *(uint*)bytes = 0x10fcfe;
        if ((int)PS4InputSource.Decode(17, sample).Buttons != 0xf3ff) return false;
        *(uint*)bytes |= 0x80000000;
        bytes[4] = 255;
        state = PS4InputSource.Decode(17, sample);
        return state.IsConnected && state.Buttons == Buttons.None && state.LeftStick == default &&
               state.LeftTrigger == 0 && state.RightTrigger == 0;
    }

    internal static int Run()
    {
        Console.WriteLine($"PAD C# {RuntimeInformation.RuntimeIdentifier} page={Environment.SystemPageSize}");
        if (RuntimeInformation.RuntimeIdentifier != "openorbis-x64" || Environment.SystemPageSize != 16384)
            return 10;
        if (!VerifyMapping()) return 1;
        Console.WriteLine("PAD C# synthetic button, stick, trigger, disconnected and intercepted reports passed");
        for (int pass = 0; pass < 2; ++pass)
        {
            using var source = new PS4InputSource();
            IInputSource input = source;
            if (input.MaximumTouchCount != 0 || input.GetTouchState().Count != 0 ||
                input.GetKeyboardState() != InputKeyboardState.Empty || input.GetMouseState().AnyButtonPressed ||
                input.SupportsGamepadVibration) return 2;
            InputGamePadFrame frame = input.GetGamePads();
            int user = frame[0].DeviceId;
            for (int i = 0; i < 8; ++i)
            {
                frame = input.GetGamePads();
                var state = frame[0];
                if (!state.IsConnected || state.IsKeyboard || state.DeviceId != user || user < 0 ||
                    state.Type != InputGamePadType.PlayStation) return 3;
                var caps = input.GetGamepadCapabilities(state);
                if (!caps.IsConnected || caps.Axes != GamepadAxes.All ||
                    caps.Buttons != (Buttons)0xf3ff || caps.Rumble != GamepadRumble.None) return 4;
                if (i == 7)
                    Console.WriteLine($"PAD C# pass={pass + 1} user={user} buttons=0x{(int)state.Buttons:x4} L={state.LeftStick.X},{state.LeftStick.Y} R={state.RightStick.X},{state.RightStick.Y} L2={state.LeftTrigger} R2={state.RightTrigger}");
            }
        }
        Console.WriteLine("PAD C# WindEngine IInputSource open, poll, close and reopen passed");
        Console.WriteLine("PAD C# PASS exit=0");
        return 0;
    }
}
