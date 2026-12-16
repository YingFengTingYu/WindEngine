using System;
using System.Collections.Generic;
using System.Windows.Forms;
using WindEngine.Input;

namespace WindEngine.Platforms.Windows.Legacy
{
    // All events and polling run on the same thread as the frame scheduler.
    internal sealed class WindowInput : IInputSource
    {
        private readonly HashSet<KeyCode> keys = new();
        private readonly Queue<InputEvent> events = new();
        private InputKeyboardState keyboard = InputKeyboardState.Empty;
        private InputMouseState mouse;
        internal WindowInput() { Touchscreen = new WindowTouch(this); }
        internal WindowTouch Touchscreen { get; }
        internal void Touch(InputTouch touch) => events.Enqueue(InputEvent.Touch(touch));

        public bool SupportsOrderedInput => true;
        public InputKeyboardState GetKeyboardState() => keyboard;
        public InputMouseState GetMouseState() => mouse;

        public bool TryDequeueInputEvent(out InputEvent item)
        {
            if (events.Count == 0) { item = default; return false; }
            item = events.Dequeue();
            return true;
        }

        public void DiscardPendingInput() => events.Clear();

        internal void Key(Keys code, bool down)
        {
            KeyCode key = (KeyCode)(int)(code & Keys.KeyCode);
            if (key == KeyCode.Unknown || (uint)key >= 512) return;
            if (!(down ? keys.Add(key) : keys.Remove(key))) return;
            keyboard = new InputKeyboardState(keys);
            events.Enqueue(InputEvent.Keyboard(keyboard));
        }

        internal void Pointer(MouseEventArgs e, MouseButtons pressed)
        {
            InputButtonState Button(MouseButtons flag) =>
                (pressed & flag) != 0 ? InputButtonState.Pressed : InputButtonState.Released;
            mouse = new InputMouseState(new InputPoint(e.X, e.Y), Button(MouseButtons.Left), Button(MouseButtons.Right),
                unchecked(mouse.ScrollWheelValue + e.Delta))
            {
                MiddleButton = Button(MouseButtons.Middle),
                XButton1 = Button(MouseButtons.XButton1),
                XButton2 = Button(MouseButtons.XButton2)
            };
            events.Enqueue(InputEvent.Mouse(mouse));
        }

        internal void Reset(bool keyboardToo)
        {
            if (!keyboardToo && !mouse.AnyButtonPressed) return;
            if (keyboardToo)
            {
                keys.Clear();
                keyboard = InputKeyboardState.Empty;
                events.Clear();
                Touchscreen.Cancel();
            }
            mouse = new InputMouseState(new InputPoint(-1, -1), default, default, mouse.ScrollWheelValue);
            events.Enqueue(new InputEvent
            {
                Kind = keyboardToo ? InputEventKind.Reset : InputEventKind.CancelMouse,
                MouseState = mouse, KeyboardState = keyboard,
                EnqueueTimestamp = System.Diagnostics.Stopwatch.GetTimestamp()
            });
        }

        public bool TryDequeueMouseState(out InputMouseState state) { state = default; return false; }
        public int? MaximumTouchCount => Touchscreen.Maximum;
        public IList<InputTouch> GetTouchState() => Touchscreen.Snapshot();
        public System.Numerics.Vector3? GetGravity() => null;
        internal XInputPads Pads { get; } = new();
        public InputGamePadFrame GetGamePads() => Pads.Poll();
        public int? ActiveGamepadId => null;
        public bool SupportsGamepadVibration => Pads.Available;
        public float DefaultVibrationStrength => 0.5f;
        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state) => Pads.Capabilities(state);
        public bool SetGamepadVibration(int deviceId, float leftMotor, float rightMotor, TimeSpan duration) =>
            Pads.Vibrate(deviceId, leftMotor, rightMotor, duration);
    }
}
