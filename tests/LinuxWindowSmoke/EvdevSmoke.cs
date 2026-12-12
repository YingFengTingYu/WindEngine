using WindEngine.Input;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.Platforms.Linux;

internal static class EvdevSmoke
{
    public static void Run(string fixture)
    {
        CheckMapping();
        string directory = Directory.CreateTempSubdirectory("wind-evdev-").FullName;
        nint library = NativeLibrary.Load(Path.GetFullPath(fixture));
        NativeLibrary.SetDllImportResolver(typeof(LinuxHost).Assembly,
            (name, _, _) => name == "libc" ? library : 0);
        var phase = Marshal.GetDelegateForFunctionPointer<SetPhase>(NativeLibrary.GetExport(library, "fixture_phase"));
        var closed = Marshal.GetDelegateForFunctionPointer<Closed>(NativeLibrary.GetExport(library, "fixture_closed"));
        var effects = Marshal.GetDelegateForFunctionPointer<Closed>(NativeLibrary.GetExport(library, "fixture_effects"));
        try
        {
            // event0 is a keyboard, event5 can fill a slot after event1 is unplugged.
            for (int i = 0; i < 6; i++) File.WriteAllText(Path.Combine(directory, $"event{i}"), "");
            using (var gamepads = new EvdevGamepads(directory))
            {
                phase(1, 1);
                gamepads.Update(true);
                var frame = gamepads.Frame;
                Check(frame[3].DeviceId == 4, "four controllers with keyboard excluded");
                Check(frame[0].Buttons == (InputGamePadButtons.A | InputGamePadButtons.DPadLeft), "initial held keys/hat");
                Check(frame[0].LeftStick == new InputPoint(1, 1) && frame[0].LeftTrigger == 1, "signed stick and unipolar trigger");
                var caps = gamepads.Capabilities(frame[0]);
                Check(caps.Name == "Xbox Fixture 1" && caps.Rumble == GamepadRumble.DualMotor
                    && caps.Axes == (GamepadAxes.LeftStick | GamepadAxes.LeftTrigger)
                    && caps.Buttons!.Value.HasFlag(InputGamePadButtons.DPadRight), "capabilities");
                Check(frame[1].Buttons == (InputGamePadButtons.X | InputGamePadButtons.Start)
                    && frame[1].RightStick == new InputPoint(1, -1) && frame[1].LeftTrigger == 1,
                    "Logitech DInput through evdev, not XInput indices");
                Check(frame[2].Buttons == InputGamePadButtons.X && frame[2].RightStick == new InputPoint(1, -1)
                    && frame[2].LeftTrigger == 1 && frame[2].RightTrigger == 0
                    && frame[2].Type == InputGamePadType.PlayStation,
                    "generic Sony evdev profile uses the correct axes and face buttons");
                Check(frame[3].Buttons == InputGamePadButtons.Y && frame[3].RightStick == new InputPoint(0, 1)
                    && frame[3].LeftTrigger == 0 && frame[3].RightTrigger == 1
                    && frame[3].Type == InputGamePadType.PlayStation,
                    "hid-playstation profile uses different axes and buttons for the same model");
                Check(gamepads.Capabilities(frame[1]).Rumble == GamepadRumble.None,
                    "read-only controller remains usable without vibration");
                Check(gamepads.SetRumble(frame[0].DeviceId, 2, float.NaN, TimeSpan.FromTicks(1)),
                    "FF_RUMBLE upload and playback, with normalized amplitudes");
                Check(gamepads.SetRumble(frame[0].DeviceId, 0.5f, 1, TimeSpan.FromDays(1)),
                    "reuse effect ID and clamp finite replay length");
                Check(!gamepads.SetRumble(frame[1].DeviceId, 1, 1, TimeSpan.FromSeconds(1)), "read-only controller cannot rumble");
                phase(1, 2);
                gamepads.Update(true);
                Check(gamepads.Frame[0] == frame[0], "incomplete SYN_DROPPED report is not published");
                phase(1, 3);
                gamepads.Update(true);
                Check(gamepads.Frame[0].Buttons == InputGamePadButtons.DPadDown, "resync on next SYN_REPORT");
                gamepads.Update(false);
                Check(!gamepads.Frame[0].IsConnected && !gamepads.SetRumble(frame[0].DeviceId, 1, 1, TimeSpan.FromSeconds(1)),
                    "background input and vibration suppressed");
                Check(effects() == ((2 << 16) | (2 << 8) | 1), "focus loss stops the effect");
                gamepads.Update(true);
                Check(gamepads.Frame[0].DeviceId == 1, "focus does not reopen device");
                phase(1, 4);
                File.Delete(Path.Combine(directory, "event1"));
                gamepads.Update(true);
                Check(gamepads.Frame[0].DeviceId == 5 && gamepads.Frame[1].DeviceId == 2,
                    "hotplug reused vacant slot without moving the other devices");
            }
            Check(closed() == 7, "all descriptors, including rejected devices, closed");
            Console.WriteLine("evdev mapping, native ABI fixture, force feedback, resync, focus and hotplug: PASS");
        }
        finally { Directory.Delete(directory, true); }
    }

    private static void CheckMapping()
    {
        var keys = new byte[EvdevMapping.KeyBytes];
        var supported = new byte[EvdevMapping.KeyBytes];
        var axisBits = new byte[EvdevMapping.AxisCount / 8];
        var axes = new EvdevAxis[EvdevMapping.AxisCount];
        Allow(supported, 0x130, 0x133, 0x134, 0x2c0, 0x2c1, 0x2c2, 0x2c3);
        Allow(keys, 0x133, 0x2c0, 0x2c2);
        Allow(axisBits, 0, 1, 18);
        axes[0] = new EvdevAxis { Minimum = 0, Maximum = 255, Value = 128 };
        axes[1] = new EvdevAxis { Minimum = -10, Maximum = 10, Value = -20 };
        axes[18] = new EvdevAxis { Minimum = 0, Maximum = 1023, Value = 1023 };

        var xbox = EvdevMapping.Create("Xbox", 3, 0x045e, 0, 0, supported, axisBits);
        var state = xbox.Read(1, keys, axes);
        Check(state.Buttons == (InputGamePadButtons.X | InputGamePadButtons.DPadLeft | InputGamePadButtons.DPadUp)
            && xbox.CapableButtons.HasFlag(InputGamePadButtons.DPadRight), "xpad button aliases and button-only D-pad");
        Check(state.LeftStick == new InputPoint(0, 1) && state.LeftTrigger == 1 && state.RightTrigger == 0,
            "unsigned center, clamp, alternate trigger");
        Allow(axisBits, 16);
        var xboxWithHat = EvdevMapping.Create("Xbox", 3, 0x045e, 0, 0, supported, axisBits);
        Check(xboxWithHat.Read(1, keys, axes).Buttons == InputGamePadButtons.X,
            "ignore trigger-happy buttons when primary D-pad exists");

        Array.Clear(axisBits);
        Allow(axisBits, 0, 1, 3, 4, 9, 10);
        axes[9] = new EvdevAxis { Minimum = 0, Maximum = 1023, Value = 1023 };
        axes[10] = new EvdevAxis { Minimum = 0, Maximum = 1023, Value = 0 };
        var bluetooth = EvdevMapping.Create("Xbox Wireless Controller", 5, 0x045e, 0x0b13, 0, supported, axisBits);
        state = bluetooth.Read(1, keys, axes);
        Check(state.LeftTrigger == 0 && state.RightTrigger == 1 &&
            bluetooth.CapableAxes.HasFlag(GamepadAxes.LeftTrigger | GamepadAxes.RightTrigger),
            "Bluetooth right GAS and left BRAKE");

        Array.Clear(supported);
        Array.Clear(keys);
        Array.Clear(axisBits);
        for (int key = 0x130; key <= 0x13e; key++) Allow(supported, key);
        Allow(supported, 0x9e); // KEY_BACK comes after the gamepad button range in SDL's evdev ordering.
        Allow(keys, 0x133, 0x9e);
        Allow(axisBits, 0, 1, 2, 3, 4, 5);
        axes[2] = new EvdevAxis { Minimum = 0, Maximum = 255, Value = 255 };
        axes[3] = new EvdevAxis { Minimum = 0, Maximum = 255, Value = 0 };
        axes[4] = new EvdevAxis { Minimum = 0, Maximum = 255, Value = 0 };
        axes[5] = new EvdevAxis { Minimum = 0, Maximum = 255, Value = 255 };
        var oneS = EvdevMapping.Create("Xbox Wireless Controller", 5, 0x045e, 0x02fd, 0x0903, supported, axisBits);
        state = oneS.Read(1, keys, axes);
        Check(state.Buttons == (InputGamePadButtons.X | InputGamePadButtons.Back)
            && state.RightStick == new InputPoint(1, 1) && state.LeftTrigger == 1 && state.RightTrigger == 0,
            "early Xbox One S Bluetooth firmware order, including low key codes");
        var otherFirmware = EvdevMapping.Create("Xbox Wireless Controller", 5, 0x045e, 0x02fd, 0x0904, supported, axisBits);
        Check(otherFirmware.Read(1, keys, axes).RightTrigger == 1,
            "do not apply an early Bluetooth mapping to a different firmware version");

        Array.Clear(supported);
        Array.Clear(keys);
        Array.Clear(axisBits);
        Allow(supported, 0x130, 0x131, 0x133, 0x134, 0x136, 0x137, 0x139, 0x13e);
        Allow(keys, 0x131, 0x136);
        Allow(axisBits, 3, 4);
        var joy = EvdevMapping.Create("Joy-Con (R)", 5, 0x057e, 0x2007, 0, supported, axisBits);
        state = joy.Read(2, keys, axes);
        Check(state.Type == InputGamePadType.JoyConRight &&
            state.Buttons == (InputGamePadButtons.B | InputGamePadButtons.LeftShoulder)
            && joy.CapableAxes == (GamepadAxes.LeftStick | GamepadAxes.LeftTrigger | GamepadAxes.RightTrigger),
            "Joy-Con rotated buttons, SL rail and capabilities");

        Array.Clear(supported);
        Allow(supported, 0x120, 0x121, 0x122, 0x123);
        Check(EvdevMapping.Create("Generic flight stick", 3, 0, 0, 0, supported, axisBits) == null,
            "unknown joystick doesn't take a gamepad slot");
    }

    private static void Allow(byte[] bits, params int[] codes)
    {
        foreach (int code in codes)
            bits[code >> 3] |= (byte)(1 << (code & 7));
    }

    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetPhase(int index, uint phase);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint Closed();
}
