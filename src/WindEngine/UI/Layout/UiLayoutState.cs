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
    private UiInvalidation pending = UiInvalidation.Measure;
    private UiSize constraint;
    private bool active;
    internal UiSize Desired { get; private set; }
    internal UiRect Bounds { get; private set; }
    internal readonly bool NeedsMeasure => (pending & UiInvalidation.Measurement) != 0;
    internal readonly bool NeedsArrange => (pending & UiInvalidation.Arrangement) != 0;
    internal readonly bool NeedsPaint => (pending & UiInvalidation.Visual) != 0;

    internal void Mark(UiInvalidation work) => pending |= work;
    internal void BeginPaint() => pending &= ~UiInvalidation.Visual;

    internal bool BeginMeasure(UiSize available)
    {
        if (active) throw new InvalidOperationException("Recursive layout of the same node.");
        if (!NeedsMeasure && constraint == available) return false;
        active = true;
        pending = UiInvalidation.Arrange;
        constraint = available;
        return true;
    }

    internal void EndMeasure(UiSize desired)
    {
        Desired = desired;
        active = false;
    }

    internal bool BeginArrange(UiRect bounds)
    {
        if (active) throw new InvalidOperationException("Recursive layout of the same node.");
        if (!NeedsArrange && Bounds == bounds) return false;
        active = true;
        pending = (pending & ~UiInvalidation.Arrangement) | UiInvalidation.Visual;
        Bounds = bounds;
        return true;
    }

    internal void EndArrange() => active = false;

    internal void Abort()
    {
        active = false;
        pending = UiInvalidation.Measure;
    }
}
