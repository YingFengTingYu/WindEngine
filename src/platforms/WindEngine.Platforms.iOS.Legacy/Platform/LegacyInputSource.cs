using WindEngine.App;
using WindEngine;

namespace WindEngine.Platforms.iOS.Legacy
{
    internal sealed class LegacyInputSource : IInputSource
    {
        private bool gravityActive;
        private GravityFilter gravity;

        internal void SetGravityActive(bool active)
        {
            if (gravityActive == active) return;
            NativeMethods.WindLegacy_SetGravityActive(active ? 1 : 0);
            gravityActive = active;
            gravity = default;
        }

        public System.Numerics.Vector3? GetGravity()
        {
            if (!gravityActive || NativeMethods.WindLegacy_ReadGravity(out float x, out float y, out float z,
                out double timestamp, out int fused, out int turns) == 0) return null;
            var sample = new System.Numerics.Vector3(x, y, z) * InputDispatcher.StandardGravity;
            gravity.Update(sample, timestamp, fused != 0);
            return gravity.Value is { } value ? GravityFilter.Rotate(value, turns) : null;
        }

        private readonly Dictionary<IntPtr, TrackedTouch> activeTouches = new();
        private List<InputTouch> pendingTouches = new();
        private List<InputTouch> touchSnapshot = new();
        private readonly List<InputTouch> stationaryTouches = new();
        private int nextTouchId = 1;
        private InputPoint lastPointerPosition;
        private readonly Queue<InputEvent> pendingEvents = [];
        private bool orderedInputActive;
        public bool SupportsOrderedInput => true;

        public bool TryDequeueInputEvent(out InputEvent inputEvent)
        {
            orderedInputActive = true;
            pendingTouches.Clear();
            return pendingEvents.TryDequeue(out inputEvent);
        }

        private void QueueTouch(InputTouch touch)
        {
            if (!orderedInputActive)
            {
                pendingTouches.Add(touch);
            }

            pendingEvents.Enqueue(InputEvent.Touch(touch));
        }

        public int? MaximumTouchCount => null;

        public InputGamePadState GetGamePadState() => LegacyGamepad.GetState();
        public InputGamePadPair GetGamePadPair() => LegacyGamepad.GetPair();
        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState pad) => LegacyGamepad.GetCapabilities(pad.DeviceId);
        public InputGamePadFrame GetGamePads() => LegacyGamepad.GetGamePads();
        public InputKeyboardState GetKeyboardState() => InputKeyboardState.Empty;
        public InputMouseState GetMouseState() => new InputMouseState(lastPointerPosition, InputButtonState.Released, InputButtonState.Released, 0);
        public void SetTouchDisplaySize(int width, int height)
        {
        }

        public IReadOnlyList<InputTouch> GetTouchState()
        {
            if (!orderedInputActive && pendingTouches.Count > 0)
            {
                List<InputTouch> reusable = touchSnapshot;
                touchSnapshot = pendingTouches;
                pendingTouches = reusable;
                pendingTouches.Clear();
                return touchSnapshot;
            }

            stationaryTouches.Clear();
            foreach (TrackedTouch touch in activeTouches.Values)
            {
                stationaryTouches.Add(new InputTouch(touch.InputTouchId, touch.Position, touch.Position, true, InputTouchState.Moved));
            }

            return stationaryTouches;
        }

        internal void Handle(int phase, nuint id, float x, float y)
        {
            InputPoint point = new InputPoint(x, y);
            if (phase == 0)
            {
                BeginTouch((nint)id, point);
            }
            else if (phase == 1)
            {
                MoveTouch((nint)id, point);
            }
            else
            {
                EndTouch((nint)id, point, phase == 2 ? InputTouchState.Released : InputTouchState.Invalid);
            }
        }

        internal void CancelAll()
        {
            LegacyGamepad.Reset();
            foreach (TrackedTouch touch in activeTouches.Values)
            {
                QueueTouch(new InputTouch(touch.InputTouchId, touch.Position, touch.Position, true, InputTouchState.Invalid));
            }

            activeTouches.Clear();
            pendingEvents.Clear();
            pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.Reset, MouseState = GetMouseState() });
        }

        private void BeginTouch(IntPtr nativeId, InputPoint position)
        {
            lastPointerPosition = position;
            TrackedTouch touch = new(nextTouchId++, position);
            activeTouches[nativeId] = touch;
            QueueTouch(new InputTouch(touch.InputTouchId, position, position, false, InputTouchState.Pressed));
        }

        private void MoveTouch(IntPtr nativeId, InputPoint position)
        {
            lastPointerPosition = position;
            if (!activeTouches.TryGetValue(nativeId, out TrackedTouch? touch))
            {
                BeginTouch(nativeId, position);
                return;
            }

            InputPoint previousPosition = touch.Position;
            touch.Position = position;
            QueueTouch(new InputTouch(touch.InputTouchId, position, previousPosition, true, InputTouchState.Moved));
        }

        private void EndTouch(IntPtr nativeId, InputPoint position, InputTouchState state)
        {
            lastPointerPosition = position;
            if (!activeTouches.Remove(nativeId, out TrackedTouch? touch))
            {
                QueueTouch(new InputTouch(nextTouchId++, position, position, false, state));
                return;
            }

            QueueTouch(new InputTouch(touch.InputTouchId, position, touch.Position, true, state));
        }

        private sealed class TrackedTouch
        {
            public TrackedTouch(int inputTouchId, InputPoint position)
            {
                InputTouchId = inputTouchId;
                Position = position;
            }

            public int InputTouchId { get; }
            public InputPoint Position { get; set; }
        }
    }
}
