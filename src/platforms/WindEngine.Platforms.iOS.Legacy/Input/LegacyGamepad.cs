using WindEngine.Input;
using Buttons = WindEngine.Input.InputGamePadButtons;
using Extended = Legacy.GCExtendedGamepad;
using Pad = Legacy.GCControllerDirectionPad;

namespace WindEngine.Platforms.iOS.Legacy.Input;

internal static unsafe class LegacyGamepad
{
    sealed class Slot
    {
        public nint Device;
        public int Id;
        public bool Pending, Reported, Nintendo;
        public InputGamePadType Type;
    }
    static readonly Slot[] slots = [new(), new(), new(), new()];
    static int generation;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    static void Pause(nint device)
    {
        foreach (var slot in slots) if (slot.Device == device) slot.Pending = true;
    }
    static void Assign(Slot slot, nint next)
    {
        if (slot.Device == next) return;
        var old = slot.Device;
        slot.Device = NSObject.Retain(next);
        slot.Pending = slot.Reported = false;
        if (old != 0)
        {
            if (!slots.Any(x => x.Device == old)) GCController.SetControllerPausedHandler(old, 0);
            NSObject.Release(old);
        }
        if (next == 0) { slot.Id = 0; return; }
        slot.Id = slots.FirstOrDefault(x => x != slot && x.Device == next)?.Id ?? ++generation;
        GCController.SetControllerPausedHandler(next, LegacyObjectBlock(&Pause));
        string category = Responds(next, "productCategory") ? ObjC.Text(GCController.ProductCategory(next)) ?? "" : "";
        string name = category + " " + ObjC.Text(GCController.VendorName(next));
        bool Has(string s) => name.Contains(s, StringComparison.OrdinalIgnoreCase);
        slot.Nintendo = category.Contains("Nintendo Switch", StringComparison.OrdinalIgnoreCase);
        slot.Type = Has("xbox") || Has("xinput") ? InputGamePadType.Xbox :
            slot.Nintendo || Has("joy-con") ? (Has("(l)"), Has("(r)")) switch
            {
                (true, false) => InputGamePadType.JoyConLeft,
                (false, true) => InputGamePadType.JoyConRight,
                _ => InputGamePadType.Switch
            } : Has("steam") ? InputGamePadType.Steam :
            Has("playstation") || Has("dualshock") || Has("dualsense") ? InputGamePadType.PlayStation : InputGamePadType.Xbox;
    }
    static nint Left(nint profile) => Responds(profile, "leftThumbstickButton") ? Extended.LeftThumbstickButton(profile) : 0;
    static nint Right(nint profile) => Responds(profile, "rightThumbstickButton") ? Extended.RightThumbstickButton(profile) : 0;
    internal static GamepadCapabilities GetCapabilities(int id)
    {
        foreach (var slot in slots)
        {
            if (slot.Device == 0 || slot.Id != id) continue;
            var ext = GCController.ExtendedGamepad(slot.Device);
            var buttons = (Buttons)0xf31f;
            if (Left(ext) != 0) buttons |= Buttons.LeftStick;
            if (Right(ext) != 0) buttons |= Buttons.RightStick;
            return new(true, null, GamepadRumble.None, buttons, ext == 0 ? GamepadAxes.None : GamepadAxes.All);
        }
        return default;
    }
    internal static InputGamePadFrame GetGamePads()
    {
        using var pool = new AutoreleasePool();
        InputGamePadFrame frame = default;
        var controllers = GCController.Controllers();
        for (int i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            nint next = 0;
            for (nuint j = 0, n = NSArray.Count(controllers); j < n; j++)
            {
                var c = NSArray.ObjectAtIndex(controllers, j);
                bool taken = false;
                for (int k = 0; k < i; k++) if (slots[k].Device == c) taken = true;
                if (taken || (GCController.ExtendedGamepad(c) == 0 && GCController.Gamepad(c) == 0)) continue;
                if (next == 0 || slot.Device == c) next = c;
                if (slot.Device == c) break;
            }
            Assign(slot, next);
            if (next != 0) frame[i] = Read(slot);
        }
        bool connected = slots.Any(s => s.Device != 0);
        if (connected != hasController)
        {
            hasController = connected;
            UIApplication.SetIdleTimerDisabled(UIApplication.SharedApplication(), (byte)(connected ? 1 : 0));
        }
        return frame;
    }
    static bool hasController;
    static InputPoint Stick(nint pad) => new(GCControllerAxisInput.Value(Pad.XAxis(pad)), GCControllerAxisInput.Value(Pad.YAxis(pad)));
    static InputGamePadState Read(Slot slot)
    {
        nint ext = Extended.SaveSnapshot(GCController.ExtendedGamepad(slot.Device));
        nint pad = ext != 0 ? ext : GCGamepad.SaveSnapshot(GCController.Gamepad(slot.Device));
        nint dpad = ext != 0 ? Extended.Dpad(pad) : GCGamepad.Dpad(pad);
        Buttons buttons = 0;
        void Test(nint input, Buttons mask) { if (GCControllerButtonInput.IsPressed(input) != 0) buttons |= mask; }
        Test(Pad.Up(dpad), Buttons.DPadUp); Test(Pad.Down(dpad), Buttons.DPadDown);
        Test(Pad.Left(dpad), Buttons.DPadLeft); Test(Pad.Right(dpad), Buttons.DPadRight);
        Test(ext != 0 ? Extended.ButtonA(pad) : GCGamepad.ButtonA(pad), Buttons.A);
        Test(ext != 0 ? Extended.ButtonB(pad) : GCGamepad.ButtonB(pad), Buttons.B);
        Test(ext != 0 ? Extended.ButtonX(pad) : GCGamepad.ButtonX(pad), Buttons.X);
        Test(ext != 0 ? Extended.ButtonY(pad) : GCGamepad.ButtonY(pad), Buttons.Y);
        Test(ext != 0 ? Extended.LeftShoulder(pad) : GCGamepad.LeftShoulder(pad), Buttons.LeftShoulder);
        Test(ext != 0 ? Extended.RightShoulder(pad) : GCGamepad.RightShoulder(pad), Buttons.RightShoulder);
        Test(Left(ext), Buttons.LeftStick); Test(Right(ext), Buttons.RightStick);
        // Legacy MFi pause is a pulse. Preserve a released sample between presses.
        slot.Reported = slot.Pending && !slot.Reported;
        if (slot.Reported) { buttons |= Buttons.Start; slot.Pending = false; }
        return new(slot.Id, GamepadButtonMapping.FromPositions(buttons, slot.Nintendo), Stick(Extended.LeftThumbstick(ext)),
            GCControllerButtonInput.Value(Extended.LeftTrigger(ext)), GCControllerButtonInput.Value(Extended.RightTrigger(ext)),
            Stick(Extended.RightThumbstick(ext)))
        { Type = slot.Type };
    }
    internal static void Reset()
    {
        foreach (var slot in slots) Assign(slot, 0);
        hasController = false;
        UIApplication.SetIdleTimerDisabled(UIApplication.SharedApplication(), 0);
    }
}
