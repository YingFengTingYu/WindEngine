using WindEngine.UI.Geometry;

namespace WindEngine.UI.Layout;

[Flags]
internal enum UiInvalidation : byte
{
    Visual = 1,
    Arrangement = 2,
    Measurement = 4,
    Arrange = Arrangement | Visual,
    Measure = Measurement | Arrange
}

/// <summary>Last valid constraints and pending work. Consume a flag before calling user code.</summary>
internal struct UiLayoutState()
{
    private enum Phase : byte { Idle, Measure, Arrange }

    private UiInvalidation pending = UiInvalidation.Measure;
    private Phase active;
    private bool retryWithBounds;
    internal readonly bool Measuring => active == Phase.Measure;
    internal readonly bool UseArrangedSize => Measuring && retryWithBounds;
    internal UiSize Constraint { get; private set; }
    internal UiSize Desired { get; private set; }
    internal UiRect Bounds { get; private set; }
    internal readonly bool NeedsMeasure => (pending & UiInvalidation.Measurement) != 0;
    internal readonly bool NeedsArrange => (pending & UiInvalidation.Arrangement) != 0;
    internal readonly bool NeedsPaint => (pending & UiInvalidation.Visual) != 0;

    internal void Mark(UiInvalidation work) => pending |= work;
    internal void BeginPaint() => pending &= ~UiInvalidation.Visual;

    internal bool BeginMeasure(UiSize available)
    {
        if (active != Phase.Idle) throw new InvalidOperationException("Recursive layout of the same node.");
        if (Constraint != available) retryWithBounds = false;
        else if (!NeedsMeasure) return false;
        active = Phase.Measure;
        pending = UiInvalidation.Arrange;
        Constraint = available;
        return true;
    }

    internal void EndMeasure(UiSize desired)
    {
        Desired = desired;
        active = Phase.Idle;
    }

    internal bool BeginArrange(UiRect bounds)
    {
        if (active != Phase.Idle) throw new InvalidOperationException("Recursive layout of the same node.");
        if (!NeedsArrange && Bounds == bounds) return false;
        active = Phase.Arrange;
        pending = (pending & ~UiInvalidation.Arrangement) | UiInvalidation.Visual;
        Bounds = bounds;
        return true;
    }

    internal void EndArrange()
    {
        // A child measured in its final slot can invalidate measurement again.
        // On a retry with the same input, that slot is a better constraint than
        // the original estimate. Keep all pending work until it is consumed.
        retryWithBounds = NeedsMeasure;
        active = Phase.Idle;
    }

    internal void Abort()
    {
        active = Phase.Idle;
        retryWithBounds = false;
        pending = UiInvalidation.Measure;
    }
}
