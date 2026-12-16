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

        // Drawing-only games poll snapshots and may never drain an event queue.
        internal bool QueueEvents { get; set; }

        internal bool Poll()
        {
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

        public IList<InputTouch> GetTouchState() => touches;
        public int? MaximumTouchCount => TouchPanel.GetCapabilities().MaximumTouchCount;
        public void DiscardPendingInput()
        {
            touches = Empty;
            events.Clear();
            held = false;
        }
        public InputKeyboardState GetKeyboardState() => InputKeyboardState.Empty;
        public InputMouseState GetMouseState() => default;
        public bool SupportsOrderedInput => QueueEvents;
        public bool TryDequeueInputEvent(out InputEvent item)
        {
            if (events.Count == 0) { item = default; return false; }
            item = events.Dequeue();
            return true;
        }
        public bool TryDequeueMouseState(out InputMouseState state) { state = default; return false; }
        public System.Numerics.Vector3? GetGravity() => null;
        public InputGamePadFrame GetGamePads() => default;
        public int? ActiveGamepadId => null;
        public bool SupportsGamepadVibration => false;
        public float DefaultVibrationStrength => 0.5f;
        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state) => default;
        public bool SetGamepadVibration(int deviceId, float leftMotor, float rightMotor, TimeSpan duration) => false;
    }
}
