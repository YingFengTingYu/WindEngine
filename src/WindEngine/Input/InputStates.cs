namespace WindEngine.Input
{
    public readonly record struct InputPoint(float X, float Y)
    {
        internal InputPoint Clamped() => new(float.IsFinite(X) ? Math.Clamp(X, -1, 1) : 0,
            float.IsFinite(Y) ? Math.Clamp(Y, -1, 1) : 0);
        public InputPoint(System.Numerics.Vector2 position) : this(position.X, position.Y) { }
    }
    public enum InputButtonState
    {
        Released,
        Pressed
    }

    internal enum MouseButton { Primary, Secondary, Middle, XButton1, XButton2 }

    public readonly record struct InputMouseState(InputPoint Position, InputButtonState LeftButton, InputButtonState RightButton, int ScrollWheelValue)
    {
        public const int WheelDeltaPerStep = 120;

        internal InputMouseState WithButton(MouseButton button, bool pressed)
        {
            var state = pressed ? InputButtonState.Pressed : InputButtonState.Released;
            return button switch
            {
                MouseButton.Primary => this with { LeftButton = state },
                MouseButton.Secondary => this with { RightButton = state },
                MouseButton.Middle => this with { MiddleButton = state },
                MouseButton.XButton1 => this with { XButton1 = state },
                MouseButton.XButton2 => this with { XButton2 = state },
                _ => this
            };
        }

        internal InputMouseState Scroll(int vertical, int horizontal) => this with
        {
            ScrollWheelValue = unchecked(ScrollWheelValue + vertical),
            HorizontalScrollWheelValue = unchecked(HorizontalScrollWheelValue + horizontal)
        };

        internal InputMouseState Canceled() => new InputMouseState(new(-1, -1), default, default, ScrollWheelValue)
        {
            HorizontalScrollWheelValue = HorizontalScrollWheelValue
        };

        public InputButtonState MiddleButton { get; init; }
        /// <summary>Cumulative horizontal wheel travel. Positive values scroll to the right.</summary>
        public int HorizontalScrollWheelValue { get; init; }
        public InputButtonState XButton1 { get; init; }
        public InputButtonState XButton2 { get; init; }
        public bool AnyButtonPressed => LeftButton == InputButtonState.Pressed || RightButton == InputButtonState.Pressed || MiddleButton == InputButtonState.Pressed || XButton1 == InputButtonState.Pressed || XButton2 == InputButtonState.Pressed;
    }

    public enum InputTouchState
    {
        Pressed,
        Moved,
        Released,
        Invalid,
        CanceledAll
    }

    public readonly record struct InputTouch(int Id, InputPoint Position, InputPoint PreviousPosition, bool HasPreviousPosition, InputTouchState State);
    public sealed class InputKeyboardState
    {
        public static InputKeyboardState Empty { get; } = new(Array.Empty<KeyCode>());

        private readonly HashSet<KeyCode> pressedKeys;
        public InputKeyboardState(IEnumerable<KeyCode> pressedKeys)
        {
            this.pressedKeys = new HashSet<KeyCode>(pressedKeys);
            this.pressedKeys.RemoveWhere(static key => key == KeyCode.Unknown || (uint)key >= 512);
        }

        public IReadOnlyCollection<KeyCode> PressedKeys => this.pressedKeys;

        internal bool SameKeys(InputKeyboardState other) => ReferenceEquals(this, other) || other != null && pressedKeys.SetEquals(other.pressedKeys);

        public bool IsKeyUp(KeyCode key)
        {
            return !this.pressedKeys.Contains(key);
        }
    }
}
