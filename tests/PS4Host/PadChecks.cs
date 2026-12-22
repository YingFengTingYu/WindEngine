using System;
using System.Runtime.InteropServices;
using WindEngine.Input;
using WindEngine.Platforms.PS4.Homebrew;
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
        if (!VerifyMapping() || !VerifyTouchpad()) return 1;
        Console.WriteLine("PAD C# synthetic button, stick, trigger, disconnected and intercepted reports passed");
        for (int pass = 0; pass < 2; ++pass)
        {
            using var source = new PS4InputSource();
            IInputSource input = source;
            if (input.MaximumTouchCount != 0 || input.GetTouchState().Count != 0 ||
                input.GetKeyboardState() != InputKeyboardState.Empty || input.GetMouseState().AnyButtonPressed ||
                input.SupportsGamepadVibration) return 2;
            source.Update();
            InputGamePadFrame frame = input.GetGamePads();
            int user = frame[0].DeviceId;
            for (int i = 0; i < 8; ++i)
            {
                source.Update();
                frame = input.GetGamePads();
                var state = frame[0];
                if (!state.IsConnected || state.IsKeyboard || state.DeviceId != user || user < 0 ||
                    state.Type != InputGamePadType.PlayStation) return 3;
                var caps = input.GetGamepadCapabilities(state);
                if (!caps.IsConnected || caps.Axes != GamepadAxes.All ||
                    caps.Buttons != (Buttons)0xf3ff || caps.Rumble != GamepadRumble.DualMotor) return 4;
                if (i == 7)
                    Console.WriteLine($"PAD C# pass={pass + 1} user={user} buttons=0x{(int)state.Buttons:x4} L={state.LeftStick.X},{state.LeftStick.Y} R={state.RightStick.X},{state.RightStick.Y} L2={state.LeftTrigger} R2={state.RightTrigger}");
            }
            if (!input.SupportsGamepadVibration || PS4InputSource.Level(.5f) != 128 ||
                input.SetGamepadVibration(-1, .1f, .2f, TimeSpan.FromMilliseconds(10))) return 5;
            if (!input.SetGamepadVibration(user, .2f, .1f, TimeSpan.FromMilliseconds(160)) ||
                !source.IsVibrating(user)) return 6;
            Thread.Sleep(60);
            if (!input.SetGamepadVibration(user, .1f, .2f, TimeSpan.FromMilliseconds(240))) return 7;
            Thread.Sleep(140);
            if (!source.IsVibrating(user)) return 8;
            long deadline = Environment.TickCount64 + 2000;
            while (source.IsVibrating(user) && Environment.TickCount64 < deadline) Thread.Sleep(5);
            if (source.IsVibrating(user)) return 9;
            if (!input.SetGamepadVibration(user, .2f, .1f, TimeSpan.FromMilliseconds(500))) return 11;
            source.SuppressUntilReleased();
            if (source.IsVibrating(user) || input.GetGamePads()[0].IsConnected) return 12;
        }
        Console.WriteLine("PAD C# touch IDs and motor replace, timed stop and suspend PASS");
        Console.WriteLine("PAD C# WindEngine IInputSource open, poll, close and reopen passed");
        Console.WriteLine("PAD C# PASS exit=0");
        return 0;
    }

    private static bool VerifyTouchpad()
    {
        var panel = new PS4Touchpad(1280, 720);
        OpenOrbis.OrbisPadTouchData sample = default;
        sample.fingers = 2;
        sample.touch[0] = new() { finger = 7, x = 960, y = 471 };
        sample.touch[1] = new() { finger = 8, x = 1920, y = 942 };
        panel.Update(0, sample, 1920, 942);
        panel.Update(1, sample, 1920, 942);
        if (panel.Events.Count != 4 || panel.Events[0].Position != new InputPoint(640, 360) ||
            panel.Events[1].Position != new InputPoint(1279, 719) ||
            panel.Events[0].Id == panel.Events[2].Id || panel.Events[1].Id == panel.Events[3].Id) return false;
        panel.BeginFrame();
        (sample.touch[0], sample.touch[1]) = (sample.touch[1], sample.touch[0]);
        sample.touch[1].x = 480;
        panel.Update(0, sample, 1920, 942);
        if (panel.Events.Count != 1 || panel.Events[0] is not
            { Id: 7, State: InputTouchState.Moved, HasPreviousPosition: true, PreviousPosition.X: 640, Position.X: 320 }) return false;
        panel.BeginFrame();
        sample.fingers = 1;
        panel.Update(0, sample, 1920, 942);
        panel.Cancel(1);
        if (panel.Events.Count != 3 || panel.Events[0].State != InputTouchState.Released ||
            panel.Events[1].State != InputTouchState.Invalid || panel.Events[2].State != InputTouchState.Invalid) return false;
        panel.BeginFrame();
        sample.fingers = 3;
        panel.Update(0, sample, 1920, 942);
        return panel.Events.Count == 1 && panel.Events[0].State == InputTouchState.Invalid;
    }
}
