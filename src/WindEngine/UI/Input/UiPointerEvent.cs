using WindEngine.Input;
using WindEngine.UI.Geometry;

namespace WindEngine.UI.Input
{
    public readonly record struct UiPointerEvent(UiPointerKind Kind, int PointerId, UiPoint Position, UiPoint PreviousPosition, UiPointerButton Button, UiPointerPhase Phase, int WheelDelta, bool IsPrimary)
    {
        public int ClickCount { get; init; }
        public double TimestampSeconds { get; init; }
        public int HorizontalWheelDelta { get; init; }
        public float WheelSteps => WheelDelta / (float)InputMouseState.WheelDeltaPerStep;
    }
}
