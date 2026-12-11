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
        var keys = new byte[96];
        keys[0x133 >> 3] |= 1 << (0x133 & 7);
        var axes = new EvdevAxis[64];
        axes[0] = new EvdevAxis { Minimum = 0, Maximum = 255, Value = 128 };
        axes[1] = new EvdevAxis { Minimum = -10, Maximum = 10, Value = -20 };
        axes[18] = new EvdevAxis { Minimum = 0, Maximum = 1023, Value = 1023 };
        var xbox = EvdevMapping.Read(1, keys, axes, "Xbox", 0x045e, 0);
        var sony = EvdevMapping.Read(1, keys, axes, "DualSense", 0x054c, 0);
        Check(xbox.Buttons == InputGamePadButtons.X && sony.Buttons == InputGamePadButtons.Y
            && sony.Type == InputGamePadType.PlayStation, "xpad alias and Sony position differ");
        Check(xbox.LeftStick == new InputPoint(0, 1) && xbox.LeftTrigger == 1 && xbox.RightTrigger == 0, "unsigned center, clamp, alternate trigger");
        Array.Clear(keys);
        keys[0x131 >> 3] |= 1 << (0x131 & 7);
        var joy = EvdevMapping.Read(2, keys, axes, "Joy-Con (R)", 0x057e, 0x2007);
        Check(joy.Type == InputGamePadType.JoyConRight && joy.Buttons == InputGamePadButtons.B,
            "Joy-Con labelled A turns into B when held horizontally");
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
