using GameController;
using WindEngine.Input;
using Buttons = WindEngine.Input.InputGamePadButtons;

namespace WindEngine.Platforms.visionOS.Input;

internal static class LegacyGamepad
{
    private static readonly Dictionary<GCController, int> identifiers = [];
    private static readonly Dictionary<int, GamepadCapabilities> capabilities = [];
    private static int nextId;

    internal static GamepadCapabilities GetCapabilities(int id) => capabilities.GetValueOrDefault(id);

    internal static InputGamePadFrame GetGamePads()
    {
        var connected = GCController.Controllers;
        InputGamePadFrame frame = default;
        capabilities.Clear();
        foreach (var controller in identifiers.Keys.Where(c => !connected.Contains(c)).ToArray())
            identifiers.Remove(controller);

        for (int i = 0; i < Math.Min(connected.Length, InputGamePadFrame.Capacity); i++)
        {
            var controller = connected[i];
            if (controller.ExtendedGamepad is not { } pad) continue;
            if (!identifiers.TryGetValue(controller, out int id)) identifiers.Add(controller, id = ++nextId);
            Buttons supported = 0, pressed = 0;
            void Button(GCControllerButtonInput? button, Buttons position)
            {
                if (button == null) return;
                supported |= position;
                if (button.IsPressed) pressed |= position;
            }

            var dpad = pad.DPad;
            Button(dpad.Up, Buttons.DPadUp);
            Button(dpad.Down, Buttons.DPadDown);
            Button(dpad.Left, Buttons.DPadLeft);
            Button(dpad.Right, Buttons.DPadRight);
            Button(pad.ButtonMenu, Buttons.Start);
            Button(pad.ButtonOptions, Buttons.Back);
            Button(pad.LeftThumbstickButton, Buttons.LeftStick);
            Button(pad.RightThumbstickButton, Buttons.RightStick);
            Button(pad.LeftShoulder, Buttons.LeftShoulder);
            Button(pad.RightShoulder, Buttons.RightShoulder);
            Button(pad.ButtonA, Buttons.A);
            Button(pad.ButtonB, Buttons.B);
            Button(pad.ButtonX, Buttons.X);
            Button(pad.ButtonY, Buttons.Y);

            string name = controller.ProductCategory.ToLowerInvariant();
            bool nintendo = name.Contains("nintendo") || name.Contains("joy-con");
            capabilities[id] = new(true, controller.ProductCategory, GamepadRumble.None, supported, GamepadAxes.All);
            static InputPoint Stick(GCControllerDirectionPad stick) => new(stick.XAxis.Value, stick.YAxis.Value);
            frame[i] = new(id, GamepadButtonMapping.FromPositions(pressed, nintendo), Stick(pad.LeftThumbstick),
                pad.LeftTrigger.Value, pad.RightTrigger.Value, Stick(pad.RightThumbstick))
            {
                Type = nintendo ? InputGamePadType.Switch :
                    name.Contains("dual") || name.Contains("playstation") ? InputGamePadType.PlayStation : InputGamePadType.Xbox
            };
        }
        return frame;
    }

    internal static void Reset()
    {
        identifiers.Clear();
        capabilities.Clear();
    }
}
