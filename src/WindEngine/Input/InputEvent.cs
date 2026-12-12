using WindEngine.Display;
using Vec2 = System.Numerics.Vector2;

namespace WindEngine.Input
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
        /// <summary>Monotonic Stopwatch ticks at capture. Zero denotes an untimed sample.</summary>
        public long EnqueueTimestamp { get; init; }
        public InputTouch TouchState { get; init; }

        /// <summary>Snapshot associated with this pointer sample by the dispatcher. Raw device coordinates remain available.</summary>
        public Viewport Viewport { get; private init; }
        public Vec2 LogicalPosition { get; private init; }
        public Vec2 PreviousLogicalPosition { get; private init; }
        public bool HandledByUI { get; internal init; }
        public bool IsInsideViewport { get; private init; }

        /// <summary>Projects a synthetic or queued pointer without replacing its timestamp or raw state.</summary>
        public InputEvent Project(Viewport viewport) => Project(viewport, System.Numerics.Matrix3x2.Identity);

        /// <summary>Applies the inverse scene transform after the viewport, in logical units.</summary>
        public InputEvent Project(Viewport viewport, System.Numerics.Matrix3x2 logicalTransform)
        {
            ArgumentNullException.ThrowIfNull(viewport);
            if (Kind is not (InputEventKind.Mouse or InputEventKind.Touch)) return this;
            var point = Kind == InputEventKind.Mouse ? MouseState.Position : TouchState.Position;
            var previous = Kind == InputEventKind.Touch && TouchState.HasPreviousPosition ? TouchState.PreviousPosition : point;
            Vec2 Map(InputPoint p) => Vec2.Transform(viewport.Transform.PixelsToLogical(p.X, p.Y), logicalTransform);
            return this with
            {
                Viewport = viewport,
                LogicalPosition = Map(point),
                PreviousLogicalPosition = Map(previous),
                IsInsideViewport = viewport.ContentPixels.Contains(point.X, point.Y)
            };
        }

        public static InputEvent Mouse(InputMouseState state) => new()
        {
            Kind = InputEventKind.Mouse,
            EnqueueTimestamp = System.Diagnostics.Stopwatch.GetTimestamp(),
            MouseState = state
        };
        public static InputEvent Keyboard(InputKeyboardState state) => new()
        {
            Kind = InputEventKind.Keyboard,
            EnqueueTimestamp = System.Diagnostics.Stopwatch.GetTimestamp(),
            KeyboardState = state ?? throw new ArgumentNullException(nameof(state))
        };
        public static InputEvent Touch(InputTouch state) => new()
        {
            Kind = InputEventKind.Touch,
            EnqueueTimestamp = System.Diagnostics.Stopwatch.GetTimestamp(),
            TouchState = state
        };
    }
}
