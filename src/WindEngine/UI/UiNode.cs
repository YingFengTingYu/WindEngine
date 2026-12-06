using System;
using System.Collections.Generic;

namespace WindEngine.UI
{
    public class UiNode : IAccessibleNode
    {
        private readonly List<UiNode> children = [];
        private UiNode[] childrenInZOrder = Array.Empty<UiNode>();
        private bool childrenInZOrderDirty = true;
        private bool enabled = true;
        private bool hitTestVisible = true;
        private UiLayoutSpec layout = UiLayoutSpec.Absolute(0f, 0f, 0f, 0f);
        private float scaleX = 1f;
        private float scaleY = 1f;
        private UiPoint scalePivot = UiPoint.Zero;
        private bool visible = true;
        private int zIndex;
        public string DebugName { get; set; } = string.Empty;
        // DebugName 是开发标识，不能作为面向玩家的无障碍名称。
        private string accessibleName = string.Empty;
        public string AccessibleName
        {
            get => accessibleName;
            set
            {
                if (accessibleName == value) return;
                accessibleName = value;
                NotifyAccessibilityChanged();
            }
        }
        private string accessibleDescription = string.Empty;
        public string AccessibleDescription
        {
            get => accessibleDescription;
            set
            {
                if (accessibleDescription == value) return;
                accessibleDescription = value;
                NotifyAccessibilityChanged();
            }
        }
        public Func<AccessibilityInfo> AccessibilityInfoProvider { get; set; }
        // 时间轴等持续变化的值只在聚焦或用户调整时朗读，主动查询仍读取最新值。
        public bool AccessibilityLiveUpdates { get; set; } = true;
        public int AccessibilityRevision { get; private set; }

        public void NotifyAccessibilityChanged() => AccessibilityRevision = unchecked(AccessibilityRevision + 1);
        public virtual AccessibilityInfo GetAccessibilityInfo()
        {
            return AccessibilityInfoProvider?.Invoke() ?? new AccessibilityInfo(AccessibleName, Description: AccessibleDescription);
        }

        internal UiServices RootServices { get; set; }
        internal UiPoint RootOrigin { get; set; }
        internal UiPoint WidgetOrigin => Parent?.WidgetOrigin ?? RootOrigin;
        internal int RootKeyboardOffsetY { get; set; }
        internal UiPoint WidgetDrawingOrigin => Parent?.WidgetDrawingOrigin ?? new(RootOrigin.X, RootOrigin.Y + RootKeyboardOffsetY);
        public UiServices Services => Parent?.Services ?? RootServices;
        public UiNode Parent { get; private set; }
        internal int PointerCaptureRevision { get; private set; }
        public IReadOnlyList<UiNode> Children => this.children;

        public bool Visible
        {
            get => this.visible;
            set
            {
                if (this.visible == value)
                {
                    return;
                }

                this.visible = value;
                if (!this.visible)
                {
                    NotifyHiddenFromTree();
                }

                InvalidateMeasure();
            }
        }

        public bool Enabled
        {
            get => this.enabled;
            set
            {
                if (this.enabled == value)
                {
                    return;
                }

                this.enabled = value;
                InvalidateVisual();
            }
        }

        public bool HitTestVisible
        {
            get => this.hitTestVisible;
            set
            {
                if (this.hitTestVisible == value)
                {
                    return;
                }

                this.hitTestVisible = value;
                InvalidateVisual();
            }
        }

        public UiToolTipNode ToolTip { get; set; }
        public UiContextMenu ContextMenu { get; set; }
        public UiDragDropBehavior DragDrop { get; set; }
        public bool IsDropTarget { get; private set; }
        public bool Focusable { get; set; }
        internal virtual bool FocusOnPointerDown => true;
        internal virtual bool SuppressesAncestorDragScroll => false;
        public bool IsFocused { get; private set; }
        public bool IsFocusVisible { get; private set; }
        public bool IsHovered { get; private set; }

        public int ZIndex
        {
            get => this.zIndex;
            set
            {
                if (this.zIndex == value)
                {
                    return;
                }

                this.zIndex = value;
                Parent?.InvalidateChildOrder();
            }
        }

        public UiHitTestMode HitTestMode { get; set; } = UiHitTestMode.ChildrenOnly;

        public UiLayoutSpec Layout
        {
            get => this.layout;
            set
            {
                if (this.layout == value)
                {
                    return;
                }

                this.layout = value ?? UiLayoutSpec.Absolute(0f, 0f, 0f, 0f);
                InvalidateMeasure();
            }
        }

        public UiNavigation Navigation { get; } = new();
        public UiSize DesiredSize { get; private set; } = UiSize.Zero;
        public UiRect Bounds { get; private set; } = UiRect.Empty;
        public bool IsMeasureDirty { get; private set; } = true;
        public bool IsArrangeDirty { get; private set; } = true;
        public bool IsVisualDirty { get; private set; } = true;

        public float ScaleX
        {
            get => this.scaleX;
            set
            {
                float normalizedValue = NormalizeScale(value);
                if (this.scaleX == normalizedValue)
                {
                    return;
                }

                this.scaleX = normalizedValue;
                InvalidateArrange();
            }
        }

        public float ScaleY
        {
            get => this.scaleY;
            set
            {
                float normalizedValue = NormalizeScale(value);
                if (this.scaleY == normalizedValue)
                {
                    return;
                }

                this.scaleY = normalizedValue;
                InvalidateArrange();
            }
        }

        public UiPoint ScalePivot
        {
            get => this.scalePivot;
            set
            {
                UiPoint normalizedValue = new(NormalizePivot(value.X), NormalizePivot(value.Y));
                if (this.scalePivot == normalizedValue)
                {
                    return;
                }

                this.scalePivot = normalizedValue;
                InvalidateArrange();
            }
        }

        public Action<UiActionContext> Pressed { get; set; }
        public Action<UiActionContext> Activated { get; set; }
        public Func<UiActionContext, UiCommand, bool> CommandRequested { get; set; }
        // 当前页面可解释 Start、功能键等手柄动作；模态作用域会独占自己的回调。
        internal Func<UiInputRouter, GamepadCommand, bool> GamepadCommandRequested { get; set; }
        internal Func<InputGamePadState, double, bool> GamepadAnalogRequested { get; set; }
        // 右摇杆可直接翻动当前页面指定的滚动区，无需转移焦点。
        internal UiScrollViewNode GamepadScrollTarget { get; set; }
        // 此按钮可用时，右摇杆优先激活按钮一次，不执行滚动或长按连发。
        internal UiNode GamepadRightStickActionTarget { get; set; }
        // 仅用于绘制，不占布局、不参与命中，也不改变命令绑定。
        internal GamepadHint? GamepadShortcut { get; set; }
        internal Func<GamepadHint?> GamepadShortcutProvider { get; set; }
        internal Func<bool> GamepadHintsEnabled { get; set; }
        internal Func<UiRect> GamepadHintBounds { get; set; }
        internal int GamepadHintIconSize { get; set; } = GamepadHintRenderer.IconSize;
        internal GamepadHintPlacement GamepadHintPlacement { get; set; } = GamepadHintPlacement.Auto;
        internal bool GamepadShowFocusHint { get; set; } = true;

        internal GamepadHint? GetGamepadShortcut() => GamepadShortcutProvider != null ? GamepadShortcutProvider() : GamepadShortcut;
        public event Action<UiNode, bool> FocusChanged;
        public event Action<UiNode, bool> HoverChanged;
        public event Action<UiNode, UiPointerEvent> PointerEventReceived;
        public event Action<UiNode, KeyCode> KeyDownReceived;
        public event Action<UiNode, KeyCode> KeyUpReceived;
        public event Action<UiNode, TextCharacter> TextInputReceived;
        public void AddChild(UiNode child)
        {
            if (child == null)
            {
                throw new ArgumentNullException(nameof(child));
            }

            if (child.Parent != null)
            {
                child.Parent.RemoveChild(child);
            }

            child.Parent = this;
            this.children.Add(child);
            InvalidateChildOrder();
            InvalidateMeasure();
        }

        public T Add<T>(T child)
            where T : UiNode
        {
            AddChild(child);
            return child;
        }

        public bool RemoveChild(UiNode child)
        {
            if (child == null || !this.children.Remove(child))
            {
                return false;
            }

            child.Parent = null;
            child.OnUnreachable();
            InvalidateChildOrder();
            InvalidateMeasure();
            return true;
        }

        public bool SetChildIndex(UiNode child, int index)
        {
            int currentIndex = this.children.IndexOf(child);
            if (currentIndex < 0)
            {
                return false;
            }

            int targetIndex = Math.Clamp(index, 0, this.children.Count - 1);
            if (currentIndex == targetIndex)
            {
                return true;
            }

            this.children.RemoveAt(currentIndex);
            this.children.Insert(targetIndex, child);
            InvalidateChildOrder();
            return true;
        }

        public void ClearChildren()
        {
            foreach (UiNode child in this.children)
            {
                child.Parent = null;
                child.OnUnreachable();
            }

            this.children.Clear();
            InvalidateChildOrder();
            InvalidateMeasure();
        }

        public void InvalidateMeasure()
        {
            IsMeasureDirty = true;
            IsArrangeDirty = true;
            IsVisualDirty = true;
            Parent?.InvalidateMeasure();
        }

        public void InvalidateArrange()
        {
            IsArrangeDirty = true;
            IsVisualDirty = true;
            Parent?.InvalidateArrange();
        }

        public void InvalidateVisual()
        {
            IsVisualDirty = true;
            Parent?.InvalidateVisual();
        }

        public void Measure(UiSize availableSize)
        {
            UiSize measuredSize = MeasureSelf(availableSize);
            MeasureChildren(measuredSize);

            DesiredSize = MeasureSelfAfterChildren(availableSize, measuredSize);
            IsMeasureDirty = false;
        }

        protected virtual void MeasureChildren(UiSize availableSize)
        {
            foreach (UiNode child in this.children) child.Measure(availableSize);
        }
        public void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            ArrangeChildren();
            IsArrangeDirty = false;
        }

        protected virtual void ArrangeChildren()
        {
            foreach (UiNode child in this.children)
            {
                UiRect childBounds = child.Layout.Arrange(new UiRect(0f, 0f, Bounds.Width, Bounds.Height), child.DesiredSize);
                child.Arrange(childBounds);
            }
        }

        public UiRect GetAbsoluteBounds()
        {
            return GetAbsoluteTransform().TransformRect(new UiRect(0f, 0f, Bounds.Width, Bounds.Height));
        }

        protected virtual bool ContainsPoint(UiPoint point)
        {
            return GetAbsoluteBounds().Contains(point);
        }

        public UiTransform GetAbsoluteTransform()
        {
            UiTransform parentTransform = Parent?.GetAbsoluteChildrenTransform() ?? UiTransform.Identity;
            return parentTransform.Append(Bounds, ScaleX, ScaleY, ScalePivot);
        }

        protected virtual UiPoint GetChildrenRenderOffset()
        {
            return UiPoint.Zero;
        }

        public UiNode HitTest(UiPoint point)
        {
            if (!Visible || !HitTestVisible || HitTestMode == UiHitTestMode.None || (!Enabled && HitTestMode != UiHitTestMode.Opaque))
            {
                return null;
            }

            if (!ContainsPoint(point))
            {
                return null;
            }

            if (HitTestMode is UiHitTestMode.ChildrenOnly or UiHitTestMode.SelfAndChildren or UiHitTestMode.Opaque)
            {
                UiNode childHit = HitTestChildren(point);
                if (childHit != null)
                {
                    return childHit;
                }
            }

            if (HitTestMode is UiHitTestMode.Self or UiHitTestMode.SelfAndChildren or UiHitTestMode.Opaque)
            {
                return this;
            }

            return null;
        }

        public void DrawTree(Graphics g)
        {
            if (!Visible)
            {
                return;
            }

            DrawSelf(g);
            DrawChildren(g);
            if (IsDropTarget && DragDrop is { } behavior)
            {
                g.SetColor(behavior.HighlightColor);
                g.DrawRect(GetAbsoluteBounds().ToRect());
            }
            IsVisualDirty = false;
        }

        internal void SetDropTarget(bool highlighted)
        {
            IsDropTarget = highlighted;
            InvalidateVisual();
        }

        public IEnumerable<UiNode> EnumerateDepthFirst()
        {
            yield return this;
            foreach (UiNode child in this.children)
            {
                foreach (UiNode descendant in child.EnumerateDepthFirst())
                {
                    yield return descendant;
                }
            }
        }

        public bool ContainsNode(UiNode node)
        {
            UiNode current = node;
            while (current != null)
            {
                if (current == this)
                {
                    return true;
                }

                current = current.Parent;
            }

            return false;
        }

        internal void SetFocused(bool focused)
        {
            if (IsFocused == focused)
            {
                return;
            }

            if (!focused)
            {
                SetFocusVisible(false);
            }

            IsFocused = focused;
            OnFocusChanged(focused);
            FocusChanged?.Invoke(this, focused);
        }

        internal void SetFocusVisible(bool focusVisible)
        {
            bool visible = focusVisible && IsFocused;
            if (IsFocusVisible == visible)
            {
                return;
            }

            IsFocusVisible = visible;
            OnFocusVisibleChanged(visible);
        }

        internal void SetHovered(bool hovered)
        {
            if (IsHovered == hovered)
            {
                return;
            }

            IsHovered = hovered;
            OnHoverChanged(hovered);
            HoverChanged?.Invoke(this, hovered);
        }

        internal bool Activate(UiInputRouter inputRouter)
        {
            if (!Enabled)
            {
                return false;
            }

            if (OnActivate(inputRouter))
            {
                return true;
            }

            if (Activated == null)
            {
                return false;
            }

            Activated(new UiActionContext(inputRouter, this));
            return true;
        }

        internal bool PressAndActivate(UiInputRouter inputRouter)
        {
            if (!Enabled)
            {
                return false;
            }

            Press(inputRouter);
            return Activate(inputRouter);
        }

        internal bool RouteCommand(UiInputRouter inputRouter, UiCommand command)
        {
            UiNode current = this;
            while (current != null)
            {
                if (current.OnCommand(inputRouter, command))
                {
                    return true;
                }

                current = current.Parent;
            }

            return false;
        }

        internal bool RouteKeyDown(UiInputRouter inputRouter, KeyCode key)
        {
            UiNode current = this;
            while (current != null)
            {
                current.KeyDownReceived?.Invoke(current, key);
                if (current.OnKeyDown(inputRouter, key))
                {
                    return true;
                }

                current = current.Parent;
            }

            return false;
        }

        internal bool RouteKeyUp(UiInputRouter inputRouter, KeyCode key)
        {
            UiNode current = this;
            while (current != null)
            {
                current.KeyUpReceived?.Invoke(current, key);
                if (current.OnKeyUp(inputRouter, key))
                {
                    return true;
                }

                current = current.Parent;
            }

            return false;
        }

        internal bool RouteTextInput(UiInputRouter inputRouter, TextCharacter character)
        {
            UiNode current = this;
            while (current != null)
            {
                current.TextInputReceived?.Invoke(current, character);
                if (current.OnTextInput(inputRouter, character))
                {
                    return true;
                }

                current = current.Parent;
            }

            return false;
        }

        internal void RouteDescendantFocused(UiInputRouter inputRouter, UiNode focusedNode, bool bringIntoView)
        {
            UiNode current = focusedNode;
            while (current != null)
            {
                current.OnFocusWithin(inputRouter, focusedNode);
                if (bringIntoView) current.OnDescendantFocused(inputRouter, focusedNode);
                current = current.Parent;
            }
        }

        protected internal virtual bool OnPointerEvent(UiInputRouter inputRouter, UiPointerEvent e)
        {
            return false;
        }

        protected internal virtual bool OnKeyDown(UiInputRouter inputRouter, KeyCode key)
        {
            return false;
        }

        protected internal virtual bool OnKeyUp(UiInputRouter inputRouter, KeyCode key)
        {
            return false;
        }

        protected internal virtual bool OnTextInput(UiInputRouter inputRouter, TextCharacter character)
        {
            return false;
        }

        protected internal virtual bool OnCommand(UiInputRouter inputRouter, UiCommand command)
        {
            if (CommandRequested?.Invoke(new UiActionContext(inputRouter, this), command) == true)
            {
                return true;
            }

            if (command == UiCommand.Activate)
            {
                return PressAndActivate(inputRouter);
            }

            return false;
        }

        /// <summary>Reports fonts whose metric changes require this node to be measured again.</summary>
        protected internal virtual void CollectLayoutFonts(Action<Font> collect) { }

        protected virtual UiSize MeasureSelf(UiSize availableSize)
        {
            float width = Layout.Width ?? availableSize.Width;
            float height = Layout.Height ?? availableSize.Height;
            return new UiSize(width, height);
        }

        protected virtual UiSize MeasureSelfAfterChildren(UiSize availableSize, UiSize measuredSize)
        {
            return measuredSize;
        }

        protected virtual void DrawSelf(Graphics g)
        {
        }

        internal virtual void UpdateTime(double now)
        {
        }

        protected virtual void DrawChildren(Graphics g)
        {
            foreach (UiNode child in GetChildrenInZOrder())
            {
                child.DrawTree(g);
            }
        }

        protected virtual void OnFocusChanged(bool focused)
        {
        }

        protected virtual void OnFocusVisibleChanged(bool focusVisible)
        {
            InvalidateVisual();
        }

        protected virtual void OnHoverChanged(bool hovered)
        {
        }

        protected virtual void OnHiddenFromTree()
        {
        }

        protected virtual void OnFocusWithin(UiInputRouter inputRouter, UiNode focusedNode) { }
        protected virtual void OnDescendantFocused(UiInputRouter inputRouter, UiNode focusedNode)
        {
        }

        protected virtual bool OnActivate(UiInputRouter inputRouter)
        {
            return false;
        }

        internal void NotifyPointerEvent(UiPointerEvent e)
        {
            PointerEventReceived?.Invoke(this, e);
        }

        public virtual void OnUnreachable() // 该Node移除或顶级RootNode被更改时调用
        {
            PointerCaptureRevision = unchecked(PointerCaptureRevision + 1);
            foreach (UiNode child in this.children)
            {
                child.OnUnreachable();
            }
        }

        private void NotifyHiddenFromTree()
        {
            PointerCaptureRevision = unchecked(PointerCaptureRevision + 1);
            OnHiddenFromTree();
            foreach (UiNode child in this.children)
            {
                child.NotifyHiddenFromTree();
            }
        }

        protected bool Press(UiInputRouter inputRouter)
        {
            if (!Enabled || Pressed == null)
            {
                return false;
            }

            Pressed(new UiActionContext(inputRouter, this));
            return true;
        }

        private TextRunCache paragraphRun;
        private PreparedTextRun PrepareParagraph(Font font, string text) => (paragraphRun ??= new()).Get(font, text);

        protected void DrawText(Graphics g, Font font, string text, Color color, UiPoint localBaseline, float horizontalScale = 1f)
            => DrawText(g, font, text, color, localBaseline, horizontalScale, 1f);

        protected void DrawText(Graphics g, Font font, string text, Color color, UiPoint localBaseline, float horizontalScale, float verticalScale, bool? rightToLeft = null)
        {
            if (font != null && !string.IsNullOrEmpty(text))
                DrawText(g, rightToLeft.HasValue ? font.PrepareRun(text, rightToLeft, 0) : PrepareParagraph(font, text),
                    color, localBaseline, horizontalScale, verticalScale);
        }

        private protected void DrawText(Graphics g, PreparedTextRun run, Color color, UiPoint localBaseline, float horizontalScale = 1, float verticalScale = 1)
        {
            UiTransform transform = GetAbsoluteTransform();
            if (run == null || transform.ScaleX <= 0 || transform.ScaleY <= 0) return;
            UiPoint screen = transform.TransformPoint(localBaseline);
            g.SetFont(run.Font);
            g.SetColor(color);
            g.DrawPreparedRun(run, screen.X, screen.Y, transform.ScaleX * horizontalScale, transform.ScaleY * verticalScale);
        }

        protected void DrawCenteredText(Graphics g, Font font, string text, Color color, UiPoint localCenterBaseline, float horizontalScale = 1f)
        {
            if (font == null || string.IsNullOrEmpty(text) || horizontalScale <= 0f)
            {
                return;
            }

            var run = PrepareParagraph(font, text);
            float textX = localCenterBaseline.X - run.Width * horizontalScale * 0.5f;
            DrawText(g, run, color, new UiPoint(textX, localCenterBaseline.Y), horizontalScale);
        }

        protected UiPoint LocalToAbsolute(UiPoint point)
        {
            return GetAbsoluteTransform().TransformPoint(point);
        }

        protected UiRect LocalToAbsolute(UiRect rect)
        {
            return GetAbsoluteTransform().TransformRect(rect);
        }

        protected UiPoint AbsoluteToLocal(UiPoint point)
        {
            UiTransform transform = GetAbsoluteTransform();
            float localX = transform.ScaleX == 0f ? 0f : (point.X - transform.OffsetX) / transform.ScaleX;
            float localY = transform.ScaleY == 0f ? 0f : (point.Y - transform.OffsetY) / transform.ScaleY;
            return new UiPoint(localX, localY);
        }

        protected virtual UiNode HitTestChildren(UiPoint point)
        {
            IReadOnlyList<UiNode> orderedChildren = GetChildrenInZOrder();
            for (int i = orderedChildren.Count - 1; i >= 0; i--)
            {
                UiNode childHit = orderedChildren[i].HitTest(point);
                if (childHit != null)
                {
                    return childHit;
                }
            }

            return null;
        }

        protected IReadOnlyList<UiNode> GetChildrenInZOrder()
        {
            if (!this.childrenInZOrderDirty)
            {
                return this.childrenInZOrder;
            }

            this.childrenInZOrder = this.children.ToArray();
            Array.Sort(this.childrenInZOrder, CompareChildZOrder);
            this.childrenInZOrderDirty = false;
            return this.childrenInZOrder;
        }

        private int CompareChildZOrder(UiNode left, UiNode right)
        {
            int zOrder = left.ZIndex.CompareTo(right.ZIndex);
            return zOrder != 0 ? zOrder : this.children.IndexOf(left).CompareTo(this.children.IndexOf(right));
        }

        private void InvalidateChildOrder()
        {
            this.childrenInZOrderDirty = true;
            InvalidateVisual();
        }

        private UiTransform GetAbsoluteChildrenTransform()
        {
            UiTransform transform = GetAbsoluteTransform();
            UiPoint offset = GetChildrenRenderOffset();
            return new UiTransform(transform.OffsetX + (offset.X * transform.ScaleX), transform.OffsetY + (offset.Y * transform.ScaleY), transform.ScaleX, transform.ScaleY);
        }

        private static float NormalizeScale(float value)
        {
            return float.IsFinite(value) ? Math.Max(0f, value) : 1f;
        }

        private static float NormalizePivot(float value)
        {
            return float.IsFinite(value) ? value : 0f;
        }
    }
}
