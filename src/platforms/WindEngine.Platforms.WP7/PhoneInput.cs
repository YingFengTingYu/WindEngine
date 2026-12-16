using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;
using WindEngine.Input;

namespace WindEngine.Platforms.WP7
{
    internal sealed class PhoneInput : IInputSource
    {
        private static readonly InputTouch[] Empty = new InputTouch[0];
        private InputTouch[] touches = Empty;
        private readonly Queue<InputEvent> events = new();
        private bool held;
        private KeyboardState keys;
        private InputKeyboardState keyboard = InputKeyboardState.Empty;

        private void PollKeyboard()
        {
            var next = Keyboard.GetState();
            if (keys == next) return;
            keys = next;
            var pressed = next.GetPressedKeys();
            var mapped = new KeyCode[pressed.Length];
            for (int i = 0; i < pressed.Length; i++)
            {
                // Both APIs use virtual key values. Collapse modifiers for UI shortcuts.
                mapped[i] = pressed[i] switch
                {
                    Keys.LeftControl or Keys.RightControl => KeyCode.Control,
                    Keys.LeftAlt or Keys.RightAlt => KeyCode.Menu,
                    Keys.LeftShift or Keys.RightShift => KeyCode.Shift,
                    _ => (KeyCode)(int)pressed[i]
                };
            }
            keyboard = mapped.Length == 0 ? InputKeyboardState.Empty : new InputKeyboardState(mapped);
            if (QueueEvents) events.Enqueue(InputEvent.Keyboard(keyboard));
        }

        // Drawing-only games poll snapshots and may never drain an event queue.
        internal bool QueueEvents { get; set; }

        internal bool Poll()
        {
            PollKeyboard();
            var samples = TouchPanel.GetState();
            if (touches.Length != samples.Count)
                touches = samples.Count == 0 ? Empty : new InputTouch[samples.Count];
            for (int i = 0; i < touches.Length; i++)
            {
                var current = samples[i];
                bool known = current.TryGetPreviousLocation(out var previous);
                var point = new InputPoint(current.Position.X, current.Position.Y);
                var prior = known ? new InputPoint(previous.Position.X, previous.Position.Y) : point;
                InputTouchState state = current.State switch
                {
                    TouchLocationState.Pressed => InputTouchState.Pressed,
                    TouchLocationState.Moved => InputTouchState.Moved,
                    TouchLocationState.Released => InputTouchState.Released,
                    _ => InputTouchState.Invalid
                };
                touches[i] = new InputTouch(current.Id, point, prior, known, state);
                if (QueueEvents) events.Enqueue(InputEvent.Touch(touches[i]));
            }
            bool pressed = GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed;
            bool edge = pressed && !held;
            held = pressed;
            return edge;
        }

        internal bool TouchDown
        {
            get
            {
                foreach (var touch in touches)
                    if (touch.State is InputTouchState.Pressed or InputTouchState.Moved) return true;
                return false;
            }
        }

        public IList<InputTouch> GetTouchState() => touches;
        public int? MaximumTouchCount => TouchPanel.GetCapabilities().MaximumTouchCount;
        public void DiscardPendingInput()
        {
            touches = Empty;
            events.Clear();
            keys = default;
            keyboard = InputKeyboardState.Empty;
            held = false;
            Gravity = null;
        }
        public InputKeyboardState GetKeyboardState() => keyboard;
        public InputMouseState GetMouseState() => default;
        public bool SupportsOrderedInput => QueueEvents;
        public bool TryDequeueInputEvent(out InputEvent item)
        {
            if (events.Count == 0) { item = default; return false; }
            item = events.Dequeue();
            return true;
        }
        public bool TryDequeueMouseState(out InputMouseState state) { state = default; return false; }
        internal System.Numerics.Vector3? Gravity { get; set; }
        public System.Numerics.Vector3? GetGravity() => Gravity;
        public InputGamePadFrame GetGamePads() => default;
        public int? ActiveGamepadId => null;
        public bool SupportsGamepadVibration => false;
        public float DefaultVibrationStrength => 0.5f;
        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state) => default;
        public bool SetGamepadVibration(int deviceId, float leftMotor, float rightMotor, TimeSpan duration) => false;
    }
}
