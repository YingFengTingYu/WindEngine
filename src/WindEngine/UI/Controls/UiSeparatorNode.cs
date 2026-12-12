using WindEngine.Graphics.Drawing;
using System;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Controls;

public sealed class UiSeparatorNode : UiNode
{
    private float thickness = 1f;
    private UiOrientation orientation;
    private Color lineColor = new(125, 132, 141);

    public UiSeparatorNode()
    {
        Layout = new UiLayoutSpec();
        HitTestMode = UiHitTestMode.None;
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

    public float Thickness
    {
        get => thickness;
        set
        {
            if (!float.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            if (thickness == value) return;
            thickness = value;
            InvalidateMeasure();
        }
    }

    public Color LineColor { get => lineColor; set { lineColor = value; InvalidateVisual(); } }

    protected override UiSize MeasureSelf(UiSize availableSize)
    {
        bool horizontal = Orientation == UiOrientation.Horizontal;
        return new(UiLayoutSpec.ClampSize(Layout.Width ?? (horizontal ? availableSize.Width : Thickness), Layout.MinWidth, Layout.MaxWidth),
            UiLayoutSpec.ClampSize(Layout.Height ?? (horizontal ? Thickness : availableSize.Height), Layout.MinHeight, Layout.MaxHeight));
    }

    protected override void DrawSelf(DrawingContext g)
    {
        bool horizontal = Orientation == UiOrientation.Horizontal;
        float width = horizontal ? Bounds.Width : Math.Min(Thickness, Bounds.Width);
        float height = horizontal ? Math.Min(Thickness, Bounds.Height) : Bounds.Height;
        UiRect line = new((Bounds.Width - width) / 2, (Bounds.Height - height) / 2, width, height);
        UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(line), LineColor);
    }
}
