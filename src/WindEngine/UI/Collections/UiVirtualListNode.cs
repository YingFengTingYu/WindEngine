using WindEngine.Graphics.Drawing;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;
using WindEngine.UI.Scrolling;

namespace WindEngine.UI.Collections;

/// <summary>A fixed-height list with a small pool of reusable rows. Bind all changing row state in SetItems.</summary>
public sealed class UiVirtualListNode : UiScrollViewNode
{
    private sealed class Row(UiVirtualListNode list) : UiMenuButtonNode
    {
        internal int Index = -1;
        internal int Version = -1;
        protected override bool OnActivate(UiInputRouter router)
        {
            int index = Index, version = Version;
            list.SelectIndex(index);
            if (version == list.version && index == list.selected) list.ItemActivated?.Invoke(list, index);
            return true;
        }
        protected override void DrawSelf(DrawingContext g)
        {
            base.DrawSelf(g);
            if (Index == list.selected)
                UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(new UiRect(0, 0, 3, Bounds.Height)), FocusColor);
        }
    }
    private readonly List<Row> rows = [];
    private Action<UiButtonNode, int> bind;
    private float itemHeight = 32;
    private int selected = -1, version;
    private bool updating, pending;
    public UiVirtualListNode()
    {
        Layout = UiLayoutSpec.Fill();
        Focusable = true;
        BounceEnabled = false;
        ScrollChanged += _ => UpdateWindow();
    }
    public int Count { get; private set; }
    public int SelectedIndex => selected;
    internal (int Version, int Index)? GetAccessibilityRow(UiNode node) =>
        node is Row row && row.Parent == this ? (row.Version, row.Index) : null;
    public float ItemHeight
    {
        get => itemHeight;
        set
        {
            if (!float.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
            if (itemHeight == value) return;
            itemHeight = value;
            InvalidateMeasure();
            UpdateWindow();
        }
    }
    public event Action<UiVirtualListNode, int> SelectionChanged;
    public event Action<UiVirtualListNode, int> ItemActivated;

    public void SetItems(int count, Action<UiButtonNode, int> bindRow)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentNullException.ThrowIfNull(bindRow);
        bind = bindRow;
        Count = count;
        bool resetSelection = selected >= count;
        if (resetSelection) selected = -1;
        RefreshItems();
        if (resetSelection) SelectionChanged?.Invoke(this, selected);
    }

    public void RefreshItems()
    {
        version++;
        UpdateWindow();
        NotifyAccessibilityChanged();
    }

    public void SelectIndex(int index)
    {
        if (index < -1 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
        bool changed = selected != index;
        selected = index;
        if (index >= 0 && Bounds.Height > 0)
        {
            float top = index * ItemHeight, bottom = top + ItemHeight;
            if (top < ScrollY) SetScrollOffset(0, top);
            else if (bottom > ScrollY + Bounds.Height) SetScrollOffset(0, ItemHeight > Bounds.Height ? top : bottom - Bounds.Height);
        }
        if (!changed) return;
        NotifyAccessibilityChanged();
        InvalidateVisual();
        SelectionChanged?.Invoke(this, selected);
    }

    // The pool consumes fixed row constraints, never the whole list viewport.
    protected override void MeasureChildren(UiSize availableSize) { }
    protected override void ArrangeChildren() => UpdateWindow();

    private void UpdateWindow()
    {
        if (updating) { pending = true; return; }
        updating = true;
        try
        {
            int passes = 0;
            do
            {
                if (++passes > 16) throw new InvalidOperationException("Virtual row binding did not converge.");
                pending = false;
                SetContentMetrics(new(Bounds.Width, Count * ItemHeight), new(Bounds.Width, Bounds.Height));
                var (first, slots) = UiRowWindow.Calculate(Count, Bounds.Height, ScrollY, ItemHeight);
                while (rows.Count > slots) { RemoveChild(rows[^1]); rows.RemoveAt(rows.Count - 1); }
                while (rows.Count < slots) rows.Add(Add(new Row(this)));
                for (int offset = 0; offset < slots; offset++)
                {
                    int index = first + offset;
                    var row = rows[index % slots];
                    if (row.Index != index || row.Version != version)
                    {
                        row.Visible = false; // Cancel an outstanding press before assigning new data.
                        row.Index = index;
                        row.Version = version;
                        row.Visible = true;
                        bind(row, index);
                        row.Focusable = false;
                        if (pending) break;
                    }
                    var rect = new UiRect(0, index * ItemHeight, Bounds.Width, ItemHeight);
                    row.Measure(new(rect.Width, rect.Height));
                    row.Arrange(rect);
                }
            } while (pending);
        }
        finally { updating = false; }
    }

    public override AccessibilityInfo GetAccessibilityInfo() => AccessibilityInfoProvider?.Invoke() ??
        new(AccessibleName, AccessibilityRole.Item, selected < 0 ? null : rows.Find(r => r.Index == selected)?.Text ?? (selected + 1).ToString(), AccessibleDescription);

    protected internal override bool OnCommand(UiInputRouter router, UiCommand command)
    {
        if (Count == 0) return base.OnCommand(router, command);
        int page = UiListNavigation.Page(Bounds.Height, ItemHeight);
        int delta = UiListNavigation.Delta(command, false, page);
        if (delta == 0) return base.OnCommand(router, command);
        SelectIndex(selected < 0 ? 0 : (int)Math.Clamp((long)selected + delta, 0, Count - 1));
        return true;
    }
    protected override bool OnActivate(UiInputRouter router)
    {
        if (selected < 0) return false;
        ItemActivated?.Invoke(this, selected);
        return true;
    }
}
