using WindEngine.Graphics.Drawing;
using System;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Controls;

public sealed class UiProgressBarNode : UiNode
{
    private float minimum;
    private float maximum = 1f;
    private float currentValue;
    private bool isIndeterminate;
    private double? animationStart;
    private float animationPosition;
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

    public bool IsIndeterminate
    {
        get => isIndeterminate;
        set
        {
            if (isIndeterminate == value)
            {
                return;
            }

            isIndeterminate = value;
            animationStart = null;
            animationPosition = 0;
            InvalidateVisual();
            NotifyAccessibilityChanged();
        }
    }

    internal override void UpdateTime(double now)
    {
        if (IsIndeterminate)
        {
            animationStart ??= now;
            double phase = (now - animationStart.Value) % 1.6d / 1.6d;
            animationPosition = (float)((1d - Math.Cos(phase * BclCompat.Tau)) * 0.5d);
            InvalidateVisual();
        }
    }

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
        new(AccessibleName, AccessibilityRole.ProgressBar,
            IsIndeterminate ? null : Fraction.ToString("P0", Services?.Localization.NumberFormat), AccessibleDescription);

    protected override UiSize MeasureSelf(UiSize availableSize)
    {
        bool horizontal = Orientation == UiOrientation.Horizontal;
        return new(UiLayoutSpec.ClampSize(Layout.Width ?? (horizontal ? availableSize.Width : 8f), Layout.MinWidth, Layout.MaxWidth),
            UiLayoutSpec.ClampSize(Layout.Height ?? (horizontal ? 8f : availableSize.Height), Layout.MinHeight, Layout.MaxHeight));
    }

    protected override void DrawSelf(DrawingContext g)
    {
        UiImageDrawing.FillRectMatrix(g, GetAbsoluteBounds(), TrackColor);
        float fraction = IsIndeterminate ? 0.28f : Fraction;
        float offset = IsIndeterminate ? animationPosition * (1 - fraction) : 0f;
        UiRect fill = Orientation == UiOrientation.Horizontal
            ? new(Bounds.Width * offset, 0, Bounds.Width * fraction, Bounds.Height)
            : new(0, Bounds.Height * (1 - fraction - offset), Bounds.Width, Bounds.Height * fraction);
        UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(fill), FillColor);
    }
}
