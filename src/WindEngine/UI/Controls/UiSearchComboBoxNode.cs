using WindEngine.Input;
using WindEngine.UI.Collections;
using WindEngine.UI.Containers;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;

namespace WindEngine.UI.Controls;

public sealed class UiSearchComboBoxNode : UiComboBoxNode
{
    public string SearchPlaceholder { get; set; } = "Search";
    public string NoResultsText { get; set; } = "No results";
    public Func<string, string, bool>? Matches { get; set; }

    protected override UiNode CreatePopup(out UiSize size)
    {
        float row = UiListNode.ItemHeight;
        int visible = Math.Min(Options.Count, Math.Max(1, MaxVisibleItems));
        size = new(Math.Max(1, Bounds.Width), row * (1 + visible));
        return new SearchPopup(this);
    }

    private sealed class SearchPopup : UiPanelNode
    {
        private readonly UiSearchComboBoxNode combo;
        private readonly List<int> indices = [];
        private readonly UiVirtualListNode results;
        private readonly UiTextInputNode query;
        private readonly UiLabelNode empty;

        internal SearchPopup(UiSearchComboBoxNode combo)
        {
            this.combo = combo;
            FillColor = combo.NormalColor;
            query = Add(new QueryEditor(this)
            {
                Font = combo.Font, Placeholder = combo.SearchPlaceholder, ReturnKeyType = TextReturnKeyType.Search
            });
            results = Add(new UiVirtualListNode { ItemHeight = UiListNode.ItemHeight });
            empty = Add(new UiLabelNode { Font = combo.Font, Text = combo.NoResultsText });
            Navigation.DefaultFocus = query;
            query.TextChanged += (_, _) => Filter();
            query.Submitted += (_, _) => Accept(results.SelectedIndex);
            results.ItemActivated += (_, index) => Accept(index);
            Filter();
        }

        private void Filter()
        {
            int current = results.SelectedIndex >= 0 ? indices[results.SelectedIndex] : combo.SelectedIndex;
            indices.Clear();
            string term = query.Text;
            for (int i = 0; i < combo.Options.Count; i++)
            {
                string label = combo.Options[i];
                if (term.Length == 0 || (combo.Matches?.Invoke(label, term) ?? label.Contains(term, StringComparison.OrdinalIgnoreCase)))
                    indices.Add(i);
            }
            results.SetItems(indices.Count, (row, i) =>
            {
                row.Font = combo.Font;
                row.Text = combo.Options[indices[i]];
            });
            empty.Visible = indices.Count == 0;
            results.Visible = !empty.Visible;
            results.SelectIndex(indices.Count == 0 ? -1 : Math.Max(0, indices.IndexOf(current)));
        }

        private void Accept(int index)
        {
            if (!combo.IsOpen || (uint)index >= indices.Count) return;
            int original = indices[index];
            combo.Close();
            combo.SelectedIndex = original;
        }

        protected override void ArrangeChildren()
        {
            float height = Math.Min(UiListNode.ItemHeight, Bounds.Height);
            query.Arrange(new(0, 0, Bounds.Width, height));
            var bounds = new UiRect(0, height, Bounds.Width, Bounds.Height - height);
            bool resized = results.Bounds != bounds;
            results.Arrange(bounds);
            empty.Arrange(bounds);
            if (resized) results.SelectIndex(results.SelectedIndex);
        }

        private sealed class QueryEditor(SearchPopup popup) : UiTextInputNode
        {
            protected internal override bool OnKeyDown(UiInputRouter router, KeyCode key)
            {
                if (!IsComposing)
                {
                    UiCommand? move = key switch { KeyCode.Up => UiCommand.MoveUp, KeyCode.Down => UiCommand.MoveDown,
                        KeyCode.Prior => UiCommand.PageUp, KeyCode.Next => UiCommand.PageDown, _ => null };
                    if (move.HasValue) return OnCommand(router, move.Value);
                }
                return base.OnKeyDown(router, key);
            }
            protected internal override bool OnCommand(UiInputRouter router, UiCommand command)
            {
                if (IsComposing && command is UiCommand.Activate or UiCommand.MoveDown or UiCommand.MoveUp) return true;
                if (command is UiCommand.MoveUp or UiCommand.MoveDown or UiCommand.PageUp or UiCommand.PageDown)
                {
                    popup.results.OnCommand(router, command);
                    return true;
                }
                return base.OnCommand(router, command);
            }
        }
    }
}
