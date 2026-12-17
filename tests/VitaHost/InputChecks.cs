using System;
using Vita;
using WindEngine.Input;
using WindEngine.Platforms.Vita;

internal static class InputChecks
{
    internal static void Keyboard()
    {
        if (VitaInlineKeyboard.Split("a我的b", 1, 2, 2) != ("ab", 1, "我的", 1) ||
            VitaInlineKeyboard.Split("a🙂b", 0, 0, 2) != ("a🙂b", 1, "", 0))
            throw new Exception("Preedit separation or UTF-16 caret");
        if (VitaInlineKeyboard.TryOpen(new("secure", 6, 6, 24, default, default) { IsSecure = true }) != null)
            throw new Exception("Inline keyboard accepted secure text");
        var state = new TextInputState("abc", 1, 1, 24, default, new(50, 60, 1, 20));
        using var keyboard = VitaInlineKeyboard.TryOpen(state) ?? throw new Exception("Vita IME open");
        if (!keyboard.Update(state, out _, out _) || keyboard.Height is <= 0 or > 544)
            throw new Exception("Vita keyboard size");
        Console.WriteLine($"Vita IME height={keyboard.Height}");
    }

    internal static void Run()
    {
        var raw = new SceCtrlData
        {
            lx = 128, ly = 128, rx = 128, ry = 128, lt = 128, rt = 255,
            Buttons = (uint)(SceCtrlButtons.SCE_CTRL_CROSS | SceCtrlButtons.SCE_CTRL_L1)
        };
        var external = VitaInput.DecodePad(2, raw, true);
        if (external.DisplayType != InputGamePadType.PlayStation ||
            external.Buttons != (InputGamePadButtons.A | InputGamePadButtons.LeftShoulder) ||
            external.RightTrigger != 1 || external.LeftTrigger < 0.5f)
            throw new Exception("External controller decoding");
        var pad = VitaInput.DecodePad(0, raw, false);
        if (pad.DisplayType != InputGamePadType.PlayStation || pad.RightTrigger != 0)
            throw new Exception("Built-in controller decoding");
        var circle = VitaInput.MapNavigation(external, true);
        if (circle.Buttons != (InputGamePadButtons.B | InputGamePadButtons.LeftShoulder) ||
            VitaInput.MapNavigation(circle, true) != external || VitaInput.MapNavigation(external, false) != external ||
            (external.Buttons & InputGamePadButtons.A) == 0) throw new Exception("UI confirm changed gameplay");
        var pair = pad with { Buttons = InputGamePadButtons.A | InputGamePadButtons.B };
        if (VitaInput.MapNavigation(pair, true) != pair) throw new Exception("Simultaneous buttons");
        var ds = VitaInput.Describe(SceCtrlExternalInputMode.SCE_CTRL_TYPE_DS4);
        if (ds.Name != "DUALSHOCK 4" || ds.Axes != GamepadAxes.All ||
            (ds.Buttons & InputGamePadButtons.RightStick) == 0 ||
            (VitaInput.Describe(0).Buttons & InputGamePadButtons.RightStick) != 0 ||
            VitaInput.DecodeBattery(5) != VitaControllerBattery.Level5 ||
            VitaInput.DecodeBattery(0xee) != VitaControllerBattery.Charging ||
            VitaInput.DecodeBattery(0xef) != VitaControllerBattery.Charged || VitaInput.DecodeBattery(6) != null)
            throw new Exception("Pad capabilities or battery");
        bool blocked = true;
        if (VitaInput.Filter(pad, ref blocked).Buttons != 0 || !blocked)
            throw new Exception("Held IME button escaped");
        VitaInput.Filter(default, ref blocked);
        if (!blocked) throw new Exception("Missed sample treated as release");
        VitaInput.Filter(pad with { Buttons = 0 }, ref blocked);
        if (blocked || VitaInput.Filter(pad, ref blocked).Buttons == 0)
            throw new Exception("Button after release lost");

        if (VitaInput.ScaleForce(3, 10, 100) != 0 || VitaInput.ScaleForce(55, 10, 100) != .5f ||
            VitaInput.ScaleForce(120, 10, 100) != 1 || VitaInput.Orientation(default) != null ||
            VitaInput.Orientation(new SceFQuaternion { w = 2 }) != System.Numerics.Quaternion.Identity)
            throw new Exception("Motion and touch force");
        var keyboard = new VitaHid();
        var input = new VitaTextInput();
        input.StartTextInput(new TextInputState("", 0, 0, 32, default, default));
        string text = "";
        int edits = 0;
        input.TextInput += (_, e) => text += e.Text;
        void Pump(long time)
        {
            keyboard.Repeat(time);
            keyboard.Pump(input, key =>
            {
                if (key != KeyCode.Back) throw new Exception("Unexpected editing key");
                edits++;
            });
        }
        keyboard.ApplyKeys(0, [4], 0);
        Pump(499);
        if (text != "a") throw new Exception("Repeat too early");
        Pump(500);
        keyboard.ApplyKeys(2, [4], 510);
        Pump(550);
        keyboard.ApplyKeys(1, [4], 560);
        Pump(600);
        keyboard.ApplyKeys(0, [], 610);
        Pump(700);
        if (text != "aaA") throw new Exception("HID modifier or release");
        keyboard.ApplyKeys(0, [42], 710);
        Pump(1210);
        Pump(5000);
        keyboard.Discard();
        Pump(6000);
        if (edits != 2 || text != "aaA") throw new Exception("Editing repeat or reset");
        Console.WriteLine("Vita input reports, release gate and key repeat OK");
    }
}
