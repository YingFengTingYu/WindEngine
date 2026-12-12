using WindEngine.Fonts;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Collections
{
    public sealed record UiTreeItem(string Id, string Text, IReadOnlyList<UiTreeItem> Children = null);

    /// <summary>An expandable single-selection tree that recycles the visible rows.</summary>
    public sealed class UiTreeViewNode : UiPanelNode
    {
        private sealed class Entry(UiTreeItem item, Entry parent)
        {
            public UiTreeItem Item { get; } = item;
            public Entry Parent { get; } = parent;
            public int Depth { get; } = parent == null ? 0 : parent.Depth + 1;
            public Entry[] Children { get; set; } = Array.Empty<Entry>();
        }

        private readonly UiVirtualListNode list;
        private readonly HashSet<string> expanded = new(StringComparer.Ordinal);
        private readonly List<Entry> visible = new();
        private readonly Dictionary<string, int> positions = new(StringComparer.Ordinal);
        private Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
        private Entry[] roots = Array.Empty<Entry>();
        private string selectedId;
        private Font font;
        private bool refreshing;

        public UiTreeViewNode()
        {
            Layout = UiLayoutSpec.Fill();
            list = Add(new UiVirtualListNode());
            Navigation.DefaultFocus = list;
            list.AccessibilityInfoProvider = GetAccessibilityInfo;
            list.CommandRequested = (_, command) => NavigateTree(command);
            list.SelectionChanged += (_, index) =>
            {
                if (!refreshing)
                {
                    PublishSelection(index < 0 ? null : visible[index]);
                }
            };
            list.ItemActivated += (_, index) =>
            {
                Entry entry = visible[index];
                if (entry.Children.Length > 0)
                {
                    SetExpanded(entry.Item.Id, !IsExpanded(entry.Item.Id));
                }

                ItemActivated?.Invoke(this, entry.Item);
            };
        }

        public Font Font
        {
            get => font;
            set
            {
                font = value;
                list.RefreshItems();
            }
        }

        public float ItemHeight { get => list.ItemHeight; set => list.ItemHeight = value; }
        public UiTreeItem SelectedItem => selectedId == null ? null : entries.GetValueOrDefault(selectedId)?.Item;
        public event Action<UiTreeViewNode, UiTreeItem> SelectionChanged;
        public event Action<UiTreeViewNode, UiTreeItem> ItemActivated;
        public event Action<UiTreeViewNode, UiTreeItem, bool> ExpansionChanged;

        public void SetItems(IEnumerable<UiTreeItem> items)
        {
            ArgumentNullException.ThrowIfNull(items);
            Dictionary<string, Entry> next = new(StringComparer.Ordinal);
            Entry[] nextRoots = ReadLevel(items, null, next);
            Stack<Entry> pending = new(nextRoots);
            while (pending.TryPop(out Entry entry))
            {
                if (entry.Item.Children is { Count: > 0 } children)
                {
                    entry.Children = ReadLevel(children, entry, next);
                    PushReverse(pending, entry.Children);
                }
            }

            roots = nextRoots;
            entries = next;
            expanded.RemoveWhere(id => !entries.TryGetValue(id, out Entry entry) || entry.Children.Length == 0);
            RefreshVisible(selectedId == null ? null : entries.GetValueOrDefault(selectedId));
        }

        public bool IsExpanded(string id) => expanded.Contains(id);

        public bool SetExpanded(string id, bool isExpanded)
        {
            if (id == null || !entries.TryGetValue(id, out Entry entry) || entry.Children.Length == 0)
            {
                return false;
            }

            bool changed = isExpanded ? expanded.Add(id) : expanded.Remove(id);
            if (changed)
            {
                RefreshVisible(selectedId == null ? null : entries.GetValueOrDefault(selectedId));
                ExpansionChanged?.Invoke(this, entry.Item, isExpanded);
            }

            return changed;
        }

        public bool SelectItem(string id)
        {
            if (id == null)
            {
                list.SelectIndex(-1);
                return true;
            }

            if (!entries.TryGetValue(id, out Entry entry))
            {
                return false;
            }

            if (!positions.TryGetValue(id, out int index))
            {
                for (Entry parent = entry.Parent; parent != null; parent = parent.Parent)
                {
                    expanded.Add(parent.Item.Id);
                }

                RefreshVisible(entry);
            }
            else
            {
                list.SelectIndex(index);
            }

            return true;
        }

        public override AccessibilityInfo GetAccessibilityInfo() => AccessibilityInfoProvider?.Invoke() ??
            new AccessibilityInfo(AccessibleName, AccessibilityRole.Item, SelectedItem?.Text, AccessibleDescription,
                selectedId != null && entries[selectedId].Children.Length > 0 ? IsExpanded(selectedId) : null);

        private bool NavigateTree(UiCommand command)
        {
            if (selectedId == null || command is not (UiCommand.MoveLeft or UiCommand.MoveRight))
            {
                return false;
            }

            Entry entry = entries[selectedId];
            if (command == UiCommand.MoveLeft)
            {
                return SetExpanded(selectedId, false) || entry.Parent != null && SelectItem(entry.Parent.Item.Id);
            }

            return entry.Children.Length > 0 && (SetExpanded(selectedId, true) || SelectItem(entry.Children[0].Item.Id));
        }

        private void RefreshVisible(Entry selection)
        {
            visible.Clear();
            positions.Clear();
            Stack<Entry> pending = new();
            PushReverse(pending, roots);
            while (pending.TryPop(out Entry entry))
            {
                positions.Add(entry.Item.Id, visible.Count);
                visible.Add(entry);
                if (expanded.Contains(entry.Item.Id))
                {
                    PushReverse(pending, entry.Children);
                }
            }

            while (selection != null && !positions.ContainsKey(selection.Item.Id))
            {
                selection = selection.Parent;
            }

            refreshing = true;
            try
            {
                list.SetItems(visible.Count, BindRow);
                list.SelectIndex(selection == null ? -1 : positions[selection.Item.Id]);
            }
            finally
            {
                refreshing = false;
            }

            PublishSelection(selection);
            list.NotifyAccessibilityChanged();
        }

        private void PublishSelection(Entry selection)
        {
            if (selectedId != selection?.Item.Id)
            {
                selectedId = selection?.Item.Id;
                list.NotifyAccessibilityChanged();
                SelectionChanged?.Invoke(this, selection?.Item);
            }
        }

        private void BindRow(UiButtonNode row, int index)
        {
            Entry entry = visible[index];
            string marker = entry.Children.Length == 0 ? "  " : IsExpanded(entry.Item.Id) ? "− " : "+ ";
            row.Font = Font;
            row.Text = marker + entry.Item.Text;
            row.TextAlignment = UiHorizontalAlignment.Left;
            row.Padding = new UiThickness(8f + entry.Depth * 16f, 0f, 8f, 0f);
        }

        private static Entry[] ReadLevel(IEnumerable<UiTreeItem> items, Entry parent, Dictionary<string, Entry> index)
        {
            List<Entry> result = new();
            foreach (UiTreeItem item in items)
            {
                if (string.IsNullOrWhiteSpace(item?.Id) || !index.TryAdd(item.Id, new Entry(item, parent)))
                {
                    throw new ArgumentException("Tree items require unique, non-empty IDs.", nameof(items));
                }

                result.Add(index[item.Id]);
            }

            return result.ToArray();
        }

        private static void PushReverse(Stack<Entry> pending, Entry[] entries)
        {
            for (int i = entries.Length - 1; i >= 0; i--)
            {
                pending.Push(entries[i]);
            }
        }
    }
}
