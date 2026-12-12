using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Containers;

/// <summary>Shared row measurement for wrapping and equal-column layouts.</summary>
public abstract class UiFlowPanelNode : UiPanelNode
{
    private readonly List<(UiNode Node, UiRect Rect)> slots = [];
    private UiThickness padding;
    private float rowSpacing, columnSpacing, contentHeight, measuredWidth = -1, measuredHeight;
    protected UiFlowPanelNode()
    {
        Layout = new UiLayoutSpec { AnchorMax = new(1,0), HorizontalAlignment = UiHorizontalAlignment.Stretch };
    }

    public UiThickness Padding { get => padding; set { if (padding == value) return; padding = value; InvalidateMeasure(); } }
    public float RowSpacing { get => rowSpacing; set { ArgumentOutOfRangeException.ThrowIfNegative(value); if (rowSpacing == value) return; rowSpacing = value; InvalidateMeasure(); } }
    public float ColumnSpacing { get => columnSpacing; set { ArgumentOutOfRangeException.ThrowIfNegative(value); if (columnSpacing == value) return; columnSpacing = value; InvalidateMeasure(); } }

    // Zero packs items at their desired widths. Positive counts divide the row into equal cells.
    protected abstract int GetColumns(float width);

    protected override void MeasureChildren(UiSize availableSize)
    {
        slots.Clear();
        measuredWidth = availableSize.Width;
        measuredHeight = availableSize.Height;
        float width = Math.Max(0, measuredWidth - Padding.Horizontal);
        int columns = GetColumns(width);
        float gap = columns > 1 ? Math.Min(ColumnSpacing, width / (columns - 1)) : ColumnSpacing;
        float cell = columns > 0 ? Math.Max(0, (width - gap * (columns - 1)) / columns) : width;
        float x = 0, y = Padding.Top, rowHeight = 0;
        int count = 0;
        foreach (var child in Tree)
        {
            if (!child.Visible) continue;
            var margin = child.Layout.Margin;
            float room = Math.Max(0, cell - margin.Horizontal);
            child.Measure(new(room, Math.Max(0, availableSize.Height - Padding.Vertical - margin.Vertical)));
            float w = columns > 0 ? room : Math.Min(room, child.DesiredSize.Width);
            float total = w + margin.Horizontal;
            if (count != 0 && (columns > 0 ? count == columns : x + total > width))
            {
                x = 0;
                y += rowHeight + RowSpacing;
                rowHeight = 0;
                count = 0;
            }
            slots.Add((child, new(Padding.Left + x + margin.Left, y + margin.Top, w, child.DesiredSize.Height)));
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height + margin.Vertical);
            x += (columns > 0 ? cell : total) + gap;
            count++;
        }
        contentHeight = y + rowHeight + Padding.Bottom;
    }

    protected override UiSize MeasureSelfAfterChildren(UiSize availableSize, UiSize measuredSize) =>
        new(measuredSize.Width, UiLayoutSpec.ClampSize(Layout.Height ?? contentHeight, Layout.MinHeight, Layout.MaxHeight));

    protected override void ArrangeChildren()
    {
        if (IsMeasureDirty || measuredWidth != Bounds.Width) MeasureChildren(new(Bounds.Width, measuredWidth < 0 ? Bounds.Height : measuredHeight));
        foreach (var slot in slots) slot.Node.Arrange(slot.Rect);
    }
}

public sealed class UiWrapPanelNode : UiFlowPanelNode
{
    protected override int GetColumns(float width) => 0;
}

public sealed class UiGridPanelNode : UiFlowPanelNode
{
    private int columns;
    private float minimumColumnWidth = 64;
    public int Columns { get => columns; set { ArgumentOutOfRangeException.ThrowIfNegative(value); if (columns == value) return; columns = value; InvalidateMeasure(); } }
    public float MinimumColumnWidth
    {
        get => minimumColumnWidth;
        set
        {
            if (!float.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
            if (minimumColumnWidth == value) return; minimumColumnWidth = value;
            InvalidateMeasure();
        }
    }
    protected override int GetColumns(float width) => Columns > 0 ? Columns :
        Math.Max(1, (int)Math.Min(int.MaxValue, Math.Floor(((double)width + ColumnSpacing) / (MinimumColumnWidth + ColumnSpacing))));
}
