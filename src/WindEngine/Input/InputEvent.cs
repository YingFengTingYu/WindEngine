namespace WindEngine
{
    public enum InputEventKind
    {
        Mouse,
        Keyboard,
        Touch,
        CancelMouse,
        Reset
    }

    // 同一个队列中的顺序就是平台接收顺序；键盘快照是该条边沿之后的状态。
    public readonly record struct InputEvent
    {
        public InputEventKind Kind { get; init; }
        public InputMouseState MouseState { get; init; }
        public InputKeyboardState KeyboardState { get; init; }
        internal long EnqueueTimestamp { get; init; }
        public InputTouch TouchState { get; init; }

        public static InputEvent Mouse(InputMouseState state) => new()
        {
            Kind = InputEventKind.Mouse,
            MouseState = state
        };
        public static InputEvent Keyboard(InputKeyboardState state) => new()
        {
            Kind = InputEventKind.Keyboard,
            KeyboardState = state
        };
        public static InputEvent Touch(InputTouch state) => new()
        {
            Kind = InputEventKind.Touch,
            EnqueueTimestamp = System.Diagnostics.Stopwatch.GetTimestamp(),
            TouchState = state
        };
    }
}
