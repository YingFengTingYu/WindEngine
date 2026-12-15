using WindEngine.Input;
using WindEngine.UI.Geometry;

namespace WindEngine.UI.Input
{
    public readonly record struct UiPointerEvent(UiPointerKind Kind, int PointerId, UiPoint Position, UiPoint PreviousPosition, UiPointerButton Button, UiPointerPhase Phase, int WheelDelta, bool IsPrimary)
    {
        /// <summary>Original host identifier for touch. PointerId is unique among concurrent touches.</summary>
        public long TouchId { get; init; } = PointerId;
        internal bool GainedFocus { get; init; }
        public int ClickCount { get; init; }
        public double TimestampSeconds { get; init; }
        public int HorizontalWheelDelta { get; init; }
        public float WheelSteps => WheelDelta / (float)InputMouseState.WheelDeltaPerStep;
    }
}
