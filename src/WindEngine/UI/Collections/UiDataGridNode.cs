using WindEngine.Graphics.Drawing;
using WindEngine.Fonts;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Collections
{
    /// <summary>The text and optional sort comparison use source row indices.</summary>
    public sealed record UiDataGridColumn(string Title, Func<int, string> GetText, Comparison<int> Compare = null, float Weight = 1f);

    /// <summary>A read-only table with a fixed header, sortable columns, and virtualized rows.</summary>
    public sealed class UiDataGridNode : UiPanelNode
    {
        private const float HeaderHeight = 28f;
        private readonly UiPanelNode header;
        private readonly UiVirtualListNode body;
        private UiDataGridColumn[] columns = Array.Empty<UiDataGridColumn>();
        private UiLayoutSpec[] cellLayouts = Array.Empty<UiLayoutSpec>();
        private int[] order = Array.Empty<int>();
        private int[] positions = Array.Empty<int>();
        private int selectedIndex = -1;
        private bool rebinding;
        private Font font;

        public UiDataGridNode()
        {
            Layout = UiLayoutSpec.Fill();
            header = Add(new UiPanelNode { Layout = UiLayoutSpec.Top(0f, 0f, 0f, HeaderHeight), FillColor = new Color(32, 38, 48) });
            body = Add(new UiVirtualListNode { Layout = UiLayoutSpec.Stretch(0f, HeaderHeight, 0f, 0f) });
            Navigation.DefaultFocus = body;
            body.SelectionChanged += (_, index) =>
            {
                if (!rebinding)
                {
                    PublishSelection(index < 0 ? -1 : order[index]);
                }
            };
            body.ItemActivated += (_, index) => ItemActivated?.Invoke(this, order[index]);
            body.AccessibilityInfoProvider = GetAccessibilityInfo;
        }

        public Font Font
        {
            get => font;
            set
            {
                font = value;
                foreach (UiButtonNode button in header.Children.Cast<UiButtonNode>())
                {
                    button.Font = value;
                }

                body.RefreshItems();
            }
        }

        public int Count => order.Length;
        public int SelectedIndex => selectedIndex;
        public int SortColumn { get; private set; } = -1;
        public bool SortDescending { get; private set; }
        public float RowHeight { get => body.ItemHeight; set => body.ItemHeight = value; }
        public event Action<UiDataGridNode, int> SelectionChanged;
        public event Action<UiDataGridNode, int> ItemActivated;

        public void SetItems(IReadOnlyList<UiDataGridColumn> columns, int count)
        {
            ArgumentNullException.ThrowIfNull(columns);
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            if (columns.Count == 0 && count != 0)
            {
                throw new ArgumentException("Data rows require at least one column.", nameof(columns));
            }

            UiDataGridColumn[] next = columns.ToArray();
            double total = 0d;
            foreach (UiDataGridColumn column in next)
            {
                if (column?.GetText == null || !float.IsFinite(column.Weight) || column.Weight <= 0f)
                {
                    throw new ArgumentException("Each column requires a text provider and a finite positive weight.", nameof(columns));
                }

                total += column.Weight;
            }

            this.columns = next;
            cellLayouts = new UiLayoutSpec[next.Length];
            double end = 0d;
            for (int i = 0; i < next.Length; i++)
            {
                float left = (float)(end / total);
                end += next[i].Weight;
                cellLayouts[i] = new UiLayoutSpec
                {
                    AnchorMin = new UiPoint(left, 0f),
                    AnchorMax = new UiPoint((float)(end / total), 1f),
                    HorizontalAlignment = UiHorizontalAlignment.Stretch,
                    VerticalAlignment = UiVerticalAlignment.Stretch
                };
            }

            SortColumn = -1;
            SortDescending = false;
            RebuildHeader();
            SetOrder(CreateOrder(count, null, false));
        }

        public void RefreshItems()
        {
            Comparison<int> comparison = SortColumn < 0 ? null : columns[SortColumn].Compare;
            SetOrder(CreateOrder(Count, comparison, SortDescending));
        }

        public bool SortByColumn(int columnIndex, bool descending = false)
        {
            if ((uint)columnIndex >= (uint)columns.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(columnIndex));
            }

            Comparison<int> comparison = columns[columnIndex].Compare;
            if (comparison == null)
            {
                return false;
            }

            int[] sorted = CreateOrder(Count, comparison, descending);
            SortColumn = columnIndex;
            SortDescending = descending;
            UpdateHeaderTitles();
            SetOrder(sorted);
            return true;
        }

        public void SelectIndex(int sourceIndex)
        {
            if (sourceIndex < -1 || sourceIndex >= Count)
            {
                throw new ArgumentOutOfRangeException(nameof(sourceIndex));
            }

            body.SelectIndex(sourceIndex < 0 ? -1 : positions[sourceIndex]);
        }

        public override AccessibilityInfo GetAccessibilityInfo() => AccessibilityInfoProvider?.Invoke() ??
            new AccessibilityInfo(AccessibleName, AccessibilityRole.Item,
                selectedIndex < 0 ? null : string.Join(", ", columns.Select(column => column.GetText(selectedIndex))), AccessibleDescription);

        private void RebuildHeader()
        {
            header.ClearChildren();
            for (int i = 0; i < columns.Length; i++)
            {
                int columnIndex = i;
                bool sortable = columns[i].Compare != null;
                var button = new HeaderButton
                {
                    Font = Font,
                    Layout = cellLayouts[i],
                    Padding = new UiThickness(8f, 0f),
                    TextAlignment = UiHorizontalAlignment.Left,
                    NormalColor = new Color(42, 64, 88),
                    Focusable = sortable,
                    HitTestMode = sortable ? UiHitTestMode.Self : UiHitTestMode.None
                };
                if (sortable)
                {
                    button.Activated = _ => SortByColumn(columnIndex, SortColumn == columnIndex && !SortDescending);
                }

                header.Add(button);
            }

            UpdateHeaderTitles();
        }

        private void UpdateHeaderTitles()
        {
            for (int i = 0; i < columns.Length; i++)
            {
                var button = (UiButtonNode)header.Children[i];
                string indicator = i != SortColumn ? string.Empty : SortDescending ? " ↓" : " ↑";
                button.Text = columns[i].Title + indicator;
                button.NotifyAccessibilityChanged();
            }
        }

        private void SetOrder(int[] next)
        {
            order = next;
            positions = new int[next.Length];
            for (int i = 0; i < next.Length; i++)
            {
                positions[next[i]] = i;
            }

            int selection = selectedIndex < next.Length ? selectedIndex : -1;
            rebinding = true;
            try
            {
                body.SetItems(next.Length, BindRow);
                body.SelectIndex(selection < 0 ? -1 : positions[selection]);
            }
            finally
            {
                rebinding = false;
            }

            PublishSelection(selection);
            body.NotifyAccessibilityChanged();
        }

        private void PublishSelection(int sourceIndex)
        {
            if (sourceIndex != selectedIndex)
            {
                selectedIndex = sourceIndex;
                body.NotifyAccessibilityChanged();
                SelectionChanged?.Invoke(this, sourceIndex);
            }
        }

        private void BindRow(UiButtonNode row, int index)
        {
            int source = order[index];
            if (row.Children.Count != columns.Length)
            {
                row.ClearChildren();
                for (int i = 0; i < columns.Length; i++)
                {
                    row.Add(new CellLabel { Padding = new UiThickness(8f, 0f) });
                }
            }

            for (int i = 0; i < columns.Length; i++)
            {
                var cell = (UiLabelNode)row.Children[i];
                cell.Layout = cellLayouts[i];
                cell.Font = Font;
                cell.Text = columns[i].GetText(source);
            }
        }

        private static int[] CreateOrder(int count, Comparison<int> compare, bool descending)
        {
            int[] sorted = Enumerable.Range(0, count).ToArray();
            if (compare != null)
            {
                Array.Sort(sorted, (left, right) =>
                {
                    int result = descending ? compare(right, left) : compare(left, right);
                    return result != 0 ? result : left.CompareTo(right);
                });
            }

            return sorted;
        }

        private sealed class HeaderButton : UiMenuButtonNode
        {
            protected override void DrawSelf(DrawingContext g)
            {
                using (var scope = g.Borrow())
                {
                    DrawingContext clipped = scope.Graphics;
                    clipped.ClipRect(GetAbsoluteBounds().ToRect());
                    base.DrawSelf(clipped);
                }
            }
        }

        private sealed class CellLabel : UiLabelNode
        {
            protected override void DrawSelf(DrawingContext g)
            {
                using (var scope = g.Borrow())
                {
                    DrawingContext clipped = scope.Graphics;
                    clipped.ClipRect(GetAbsoluteBounds().ToRect());
                    base.DrawSelf(clipped);
                }
            }
        }
    }
}
