using System;
using System.Collections.Generic;
using WindEngine.Fonts;

namespace WindEngine.UI
{
    public class UiListNode : UiScrollViewNode
    {
        private int selectedIndex = -1;
        public const int ItemHeight = 32;
        public UiListNode()
        {
            ItemsPanel = Add(new UiStackPanelNode { DebugName = "UiListItemsPanel", Layout = new UiLayoutSpec { AnchorMin = UiPoint.Zero, AnchorMax = new UiPoint(1f, 0f), HorizontalAlignment = UiHorizontalAlignment.Stretch }, Orientation = UiOrientation.Vertical, HorizontalContentAlignment = UiHorizontalAlignment.Stretch, VerticalContentAlignment = UiVerticalAlignment.Top, HitTestMode = UiHitTestMode.ChildrenOnly });
        }

        public UiStackPanelNode ItemsPanel { get; }
        public IReadOnlyList<UiNode> Items => ItemsPanel.Children;
        public int SelectedIndex { get => this.selectedIndex; set => SelectIndex(value); }
        public UiNode SelectedItem => this.selectedIndex >= 0 && this.selectedIndex < Items.Count ? Items[this.selectedIndex] : null;
        public bool SelectOnFocus { get; set; } = true;

        public event Action<UiListNode, int> SelectionChanged;
        public T AddItem<T>(T item)
            where T : UiNode
        {
            if (item == null)
            {
                throw new ArgumentNullException(nameof(item));
            }

            ItemsPanel.AddChild(item);
            return item;
        }

        public UiButtonNode AddTextItem(string text, Font font, UiStyle style)
        {
            UiButtonNode item = new()
            {
                DebugName = text,
                Text = text,
                Font = font,
                Layout = new UiLayoutSpec
                {
                    AnchorMin = UiPoint.Zero,
                    AnchorMax = new UiPoint(1f, 0f),
                    Height = ItemHeight,
                    HorizontalAlignment = UiHorizontalAlignment.Stretch
                }
            };
            if (style != null)
            {
                item.ApplyStyle(style);
            }

            item.Activated = _ => SelectItem(item);
            AddItem(item);
            return item;
        }

        public void ClearItems()
        {
            ItemsPanel.ClearChildren();
            SelectIndex(-1);
        }

        public void SelectItem(UiNode item)
        {
            SelectIndex(IndexOf(item));
        }

        public void SelectIndex(int index)
        {
            int normalizedIndex = index >= 0 && index < Items.Count ? index : -1;
            if (this.selectedIndex == normalizedIndex)
            {
                return;
            }

            this.selectedIndex = normalizedIndex;
            SelectionChanged?.Invoke(this, this.selectedIndex);
            InvalidateVisual();
        }

        protected internal override bool OnCommand(UiInputRouter inputRouter, UiCommand command)
        {
            bool isHorizontal = ItemsPanel.Orientation == UiOrientation.Horizontal;
            switch (command)
            {
                case UiCommand.MoveUp:
                    return !isHorizontal && MoveSelection(inputRouter, -1);
                case UiCommand.MoveDown:
                    return !isHorizontal && MoveSelection(inputRouter, 1);
                case UiCommand.MoveLeft:
                    return isHorizontal && MoveSelection(inputRouter, -1);
                case UiCommand.MoveRight:
                    return isHorizontal && MoveSelection(inputRouter, 1);
                case UiCommand.PageUp:
                    return MoveSelection(inputRouter, -GetPageItemCount());
                case UiCommand.PageDown:
                    return MoveSelection(inputRouter, GetPageItemCount());
                default:
                    return base.OnCommand(inputRouter, command);
            }
        }

        protected override void OnDescendantFocused(UiInputRouter inputRouter, UiNode focusedNode)
        {
            base.OnDescendantFocused(inputRouter, focusedNode);
            if (!SelectOnFocus)
            {
                return;
            }

            int focusedIndex = IndexOfContainingItem(focusedNode);
            if (focusedIndex >= 0)
            {
                SelectIndex(focusedIndex);
            }
        }

        private int IndexOf(UiNode item)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                if (Items[i] == item)
                {
                    return i;
                }
            }

            return -1;
        }

        private bool MoveSelection(UiInputRouter inputRouter, int delta)
        {
            if (Items.Count == 0)
            {
                return false;
            }

            int currentIndex = IndexOfContainingItem(inputRouter.FocusedNode);
            if (currentIndex < 0)
            {
                currentIndex = SelectedIndex;
            }

            int nextIndex = currentIndex < 0 ? 0 : currentIndex + delta;
            if (nextIndex < 0 || nextIndex >= Items.Count)
            {
                return false;
            }

            UiNode item = Items[nextIndex];
            SelectIndex(nextIndex);
            // 回调可能重建列表或改选其他项，不能再按旧索引移动焦点。
            if (SelectedItem != item)
            {
                return true;
            }

            if (inputRouter.CanFocus(item))
            {
                inputRouter.SetFocus(item);
            }
            else
            {
                inputRouter.FocusDefault(item);
            }

            BringIntoView(item);
            return true;
        }

        private int GetPageItemCount()
        {
            bool isHorizontal = ItemsPanel.Orientation == UiOrientation.Horizontal;
            float itemExtent = 1f;
            if (Items.Count > 0)
            {
                itemExtent = isHorizontal ? Math.Max(1f, Items[0].Bounds.Width + ItemsPanel.Spacing) : Math.Max(1f, Items[0].Bounds.Height + ItemsPanel.Spacing);
            }

            float viewportExtent = isHorizontal ? ViewportSize.Width : ViewportSize.Height;
            return Math.Max(1, (int)Math.Floor(viewportExtent / itemExtent));
        }

        private int IndexOfContainingItem(UiNode node)
        {
            if (node == null)
            {
                return -1;
            }

            for (int i = 0; i < Items.Count; i++)
            {
                if (Items[i].ContainsNode(node))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
