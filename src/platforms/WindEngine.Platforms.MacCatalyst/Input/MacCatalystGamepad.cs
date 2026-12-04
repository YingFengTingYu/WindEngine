using GameController;
using CoreHaptics;
using System;

namespace WindEngine.Platforms.MacCatalyst
{
    internal sealed class MacCatalystGamepad
    {
        private IntPtr controllerHandle;
        private int generation;
        private int nextDeviceId;
        private readonly System.Collections.Generic.Dictionary<IntPtr, int> deviceIds = new();
        private readonly AppleGamepadHaptics haptics = new();
        private GCController Find(int id)
        {
            foreach (var pad in GCController.Controllers)
                if (deviceIds.TryGetValue(pad.Handle, out int found) && found == id) return pad;
            return null;
        }
        public GamepadCapabilities GetCapabilities(int id) => AppleGamepadHaptics.Describe(Find(id));
        public bool SetVibration(int id, float low, float high, TimeSpan duration) => haptics.Play(Find(id), low, high, duration);
        public void SetVibration(int id, TimeSpan duration) => SetVibration(id, 0.5f, 0.5f, duration);
        public void StopVibration() => haptics.Clear();

        public InputGamePadState GetState() => GetState(GCController.Controllers);

        private InputGamePadState GetState(GCController[] controllers)
        {
            GCController? selected = null;
            foreach (GCController controller in controllers)
            {
                if (controller.ExtendedGamepad == null)
                {
                    continue;
                }

                if (selected == null || controller.Handle == controllerHandle)
                {
                    selected = controller;
                }

                if (controller.Handle == controllerHandle)
                {
                    break;
                }
            }

            if (selected == null)
            {
                StopVibration();
                controllerHandle = IntPtr.Zero;
                return default;
            }

            if (controllerHandle != selected.Handle)
            {
                controllerHandle = selected.Handle;
                generation = GetDeviceId(selected.Handle);
            }

            return ReadController(selected, generation);
        }

        private int GetDeviceId(IntPtr handle)
        {
            if (!deviceIds.TryGetValue(handle, out int id))
            {
                deviceIds.Add(handle, id = ++nextDeviceId);
            }

            return id;
        }

        public InputGamePadPair GetPair() => GetGamePads().Pair;
        public InputGamePadFrame GetGamePads()
        {
            GCController[] controllers = GCController.Controllers;
            foreach (var entry in deviceIds)
            {
                bool connected = false;
                foreach (var pad in controllers) if (pad.Handle == entry.Key) { connected = true; break; }
                if (!connected) { haptics.Stop(entry.Key); deviceIds.Remove(entry.Key); }
            }
            InputGamePadFrame frame = default;
            frame[0] = GetState(controllers);
            int count = 1;
            foreach (GCController controller in controllers)
            {
                if (controller.Handle == controllerHandle || controller.ExtendedGamepad == null) continue;
                frame[count++] = ReadController(controller, GetDeviceId(controller.Handle));
                if (count == InputGamePadFrame.Capacity) break;
            }
            return frame;
        }

        private static InputGamePadState ReadController(GCController selected, int deviceId)
        {
            using GCController snapshot = selected.Capture();
            GCExtendedGamepad? pad = snapshot.ExtendedGamepad;
            if (pad == null)
            {
                return default;
            }

            InputGamePadButtons buttons = InputGamePadButtons.None;
            AddButton(pad.ButtonA, InputGamePadButtons.A);
            AddButton(pad.ButtonB, InputGamePadButtons.B);
            AddButton(pad.ButtonX, InputGamePadButtons.X);
            AddButton(pad.ButtonY, InputGamePadButtons.Y);
            AddButton(pad.ButtonMenu, InputGamePadButtons.Start);
            AddButton(pad.ButtonOptions, InputGamePadButtons.Back);
            AddButton(pad.LeftThumbstickButton, InputGamePadButtons.LeftStick);
            AddButton(pad.RightThumbstickButton, InputGamePadButtons.RightStick);
            AddButton(pad.LeftShoulder, InputGamePadButtons.LeftShoulder);
            AddButton(pad.RightShoulder, InputGamePadButtons.RightShoulder);
            AddButton(pad.DPad.Up, InputGamePadButtons.DPadUp);
            AddButton(pad.DPad.Down, InputGamePadButtons.DPadDown);
            AddButton(pad.DPad.Left, InputGamePadButtons.DPadLeft);
            AddButton(pad.DPad.Right, InputGamePadButtons.DPadRight);
            // GameController 已按握持方式标准化位置；不要再次旋转单只 Joy-Con。
            bool nintendo = GamepadButtonMapping.IsNintendoLayout(selected.ProductCategory) || GamepadButtonMapping.IsNintendoLayout(selected.VendorName);
            buttons = GamepadButtonMapping.FromPositions(buttons, nintendo);
            return new InputGamePadState(deviceId, buttons, new InputPoint(pad.LeftThumbstick.XAxis.Value, pad.LeftThumbstick.YAxis.Value), pad.LeftTrigger.Value, pad.RightTrigger.Value, new InputPoint(pad.RightThumbstick.XAxis.Value, pad.RightThumbstick.YAxis.Value))
            {
                Type = GamepadButtonMapping.Classify(selected.ProductCategory + " " + selected.VendorName)
            };
            void AddButton(GCControllerButtonInput? input, InputGamePadButtons button)
            {
                if (input?.IsPressed == true)
                {
                    buttons |= button;
                }
            }
        }
    }
}
