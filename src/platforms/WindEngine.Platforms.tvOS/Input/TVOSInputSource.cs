namespace WindEngine.Platforms.tvOS
{
    using WindEngine;

    public sealed class TVOSInputSource : IInputSource
    {
        private readonly TVOSGamepad gamepad = new();
        private readonly Func<bool> nativeInputPresented;
        private readonly TVOSRemotePointer remote = new();
        private InputGamePadFrame previousGamepads;
        private bool active;
        public TVOSInputSource(Func<bool> nativeInputPresented)
        {
            this.nativeInputPresented = nativeInputPresented;
        }

        public bool IsActive
        {
            get => active;
            set
            {
                active = value;
                remote.SetEnabled(CanReadInput);
            }
        }

        public bool MouseAvailable { get; private set; }
        public bool RemoteCursorVisible => CanReadInput && MouseAvailable && remote.Active;
        public InputPoint RemoteCursorPosition => remote.Position;
        public Action? PointerHidden { get; set; }
        public int? MaximumTouchCount => 0;
        public bool SupportsGamepadVibration => true;
        public bool SupportsOrderedInput => true;
        private bool CanReadInput => IsActive && !nativeInputPresented();
        public bool RemoteInputEnabled => CanReadInput;

        public void SetMouseInputMode(bool enabled) => MouseAvailable = enabled;
        internal void OnRemoteInput(TVOSRemoteState state)
        {
            remote.SetEnabled(CanReadInput);
            remote.Submit(state);
        }

        public void AdvanceRemote(double elapsedSeconds)
        {
            remote.SetEnabled(CanReadInput);
            remote.Advance(elapsedSeconds);
        }

        public void CancelRemoteInput() => remote.Suspend();
        public bool TryDequeueInputEvent(out InputEvent inputEvent)
        {
            remote.SetEnabled(CanReadInput);
            if (!remote.TryDequeue(out inputEvent))
            {
                return false;
            }

            if (inputEvent.Kind == InputEventKind.CancelMouse)
            {
                MouseAvailable = false;
                PointerHidden?.Invoke();
            }

            return true;
        }

        public InputGamePadState GetGamePadState() => GetGamePadPair().Primary;
        public InputGamePadPair GetGamePadPair() => GetGamePads().Pair;
        public InputGamePadFrame GetGamePads()
        {
            remote.SetEnabled(CanReadInput);
            InputGamePadFrame current = CanReadInput ? gamepad.GetGamePads() : default;
            for (int i = 0; i < InputGamePadFrame.Capacity; i++)
            {
                if (HasActivity(current[i], previousGamepads[i])) { remote.Suspend(); break; }
            }

            previousGamepads = current;
            return current;
        }

        private static bool HasActivity(InputGamePadState current, InputGamePadState previous)
        {
            if (!current.IsConnected)
            {
                return false;
            }

            if (current.DeviceId != previous.DeviceId)
            {
                previous = default;
            }

            return (current.Buttons & ~previous.Buttons) != 0 || StickMoved(current.LeftStick, previous.LeftStick) || StickMoved(current.RightStick, previous.RightStick) || current.LeftTrigger > 0.2f && Math.Abs(current.LeftTrigger - previous.LeftTrigger) > 0.05f || current.RightTrigger > 0.2f && Math.Abs(current.RightTrigger - previous.RightTrigger) > 0.05f;
        }

        private static bool StickMoved(InputPoint current, InputPoint previous) => (Math.Abs(current.X) > 0.2f || Math.Abs(current.Y) > 0.2f) && (Math.Abs(current.X - previous.X) > 0.05f || Math.Abs(current.Y - previous.Y) > 0.05f);
        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState pad) => gamepad.GetCapabilities(pad.DeviceId);
        public bool SetGamepadVibration(int id, float low, float high, TimeSpan duration) =>
            CanReadInput && gamepad.SetVibration(id, low, high, duration);

        public void SetGamepadVibration(int deviceId, TimeSpan duration)
        {
            if (CanReadInput)
            {
                gamepad.SetVibration(deviceId, duration);
            }
            else
            {
                gamepad.StopVibration();
            }
        }

        public void StopVibration() => gamepad.StopVibration();
        public InputKeyboardState GetKeyboardState() => InputKeyboardState.Empty;
        public InputMouseState GetMouseState() => remote.MouseState;
        public IReadOnlyList<InputTouch> GetTouchState() => Array.Empty<InputTouch>();
        public void SetTouchDisplaySize(int width, int height) => remote.Resize(width, height);
    }
}
