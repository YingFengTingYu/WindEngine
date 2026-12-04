using System;

namespace WindEngine.UI;

public sealed class UiProgressBarNode : UiNode
{
    private float minimum;
    private float maximum = 1f;
    private float currentValue;
    private UiOrientation orientation;
    private Color trackColor = new(22, 30, 40);
    private Color fillColor = new(92, 162, 208);

    public UiProgressBarNode()
    {
        Layout = new UiLayoutSpec();
        HitTestMode = UiHitTestMode.None;
    }

    public float Minimum
    {
        get => minimum;
        set => SetRange(value, Math.Max(maximum, value));
    }

    public float Maximum
    {
        get => maximum;
        set => SetRange(Math.Min(minimum, value), value);
    }

    public float Value
    {
        get => currentValue;
        set
        {
            if (!float.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
            float clamped = Math.Clamp(value, minimum, maximum);
            if (currentValue == clamped) return;
            currentValue = clamped;
            InvalidateVisual();
            NotifyAccessibilityChanged();
        }
    }

    public UiOrientation Orientation
    {
        get => orientation;
        set
        {
            if (orientation == value) return;
            orientation = value;
            InvalidateMeasure();
        }
    }

    public Color TrackColor { get => trackColor; set { trackColor = value; InvalidateVisual(); } }
    public Color FillColor { get => fillColor; set { fillColor = value; InvalidateVisual(); } }

    public void SetRange(float minimum, float maximum)
    {
        if (!float.IsFinite(minimum)) throw new ArgumentOutOfRangeException(nameof(minimum));
        if (!float.IsFinite(maximum) || maximum < minimum) throw new ArgumentOutOfRangeException(nameof(maximum));
        if (this.minimum == minimum && this.maximum == maximum) return;
        this.minimum = minimum;
        this.maximum = maximum;
        currentValue = Math.Clamp(currentValue, minimum, maximum);
        InvalidateVisual();
        NotifyAccessibilityChanged();
    }

    private float Fraction => maximum == minimum ? 0f :
        (float)(((double)currentValue - minimum) / ((double)maximum - minimum));

    public override AccessibilityInfo GetAccessibilityInfo() => AccessibilityInfoProvider?.Invoke() ??
        new(AccessibleName, AccessibilityRole.ProgressBar, Fraction.ToString("P0", Services?.Localization.NumberFormat), AccessibleDescription);

    protected override UiSize MeasureSelf(UiSize availableSize)
    {
        bool horizontal = Orientation == UiOrientation.Horizontal;
        return new(UiLayoutSpec.ClampSize(Layout.Width ?? (horizontal ? availableSize.Width : 8f), Layout.MinWidth, Layout.MaxWidth),
            UiLayoutSpec.ClampSize(Layout.Height ?? (horizontal ? 8f : availableSize.Height), Layout.MinHeight, Layout.MaxHeight));
    }

    protected override void DrawSelf(Graphics g)
    {
        UiImageDrawing.FillRectMatrix(g, GetAbsoluteBounds(), TrackColor);
        float fraction = Fraction;
        UiRect fill = Orientation == UiOrientation.Horizontal
            ? new(0, 0, Bounds.Width * fraction, Bounds.Height)
            : new(0, Bounds.Height * (1 - fraction), Bounds.Width, Bounds.Height * fraction);
        UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(fill), FillColor);
    }
}
