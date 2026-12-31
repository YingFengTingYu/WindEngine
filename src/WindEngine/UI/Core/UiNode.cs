using WindEngine.Input;
using WindEngine.Graphics.Drawing;
using WindEngine.Display;
using System;
using System.Collections.Generic;
using WindEngine.Fonts;
using WindEngine.Text.Layout;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;
using WindEngine.UI.Overlays;
using WindEngine.UI.Scrolling;

namespace WindEngine.UI.Core
{
    public class UiNode : IAccessibleNode
    {
        internal UiNodeTree Tree { get; }

        public UiNode() => Tree = new(this);

        private UiNodeGeometry geometry;
        private bool enabled = true;
        private bool hitTestVisible = true;
        private UiLayoutSpec layout;
        private float scaleX = 1f;
        private float scaleY = 1f;
        private UiPoint scalePivot = UiPoint.Zero;
        private bool visible = true;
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
        public Func<AccessibilityInfo>? AccessibilityInfoProvider { get; set; }
        // 时间轴等持续变化的值只在聚焦或用户调整时朗读，主动查询仍读取最新值。
        public bool AccessibilityLiveUpdates { get; set; } = true;
        public int AccessibilityRevision { get; private set; }

        public void NotifyAccessibilityChanged() => AccessibilityRevision = unchecked(AccessibilityRevision + 1);
        public virtual AccessibilityInfo GetAccessibilityInfo()
        {
            return AccessibilityInfoProvider?.Invoke() ?? new AccessibilityInfo(AccessibleName, Description: AccessibleDescription);
        }

        internal UiRoot RegisteredRoot { get; set; }
        internal UiServices RootServices { get; set; }
        internal UiPoint RootOrigin { get; set; }
        internal UiPoint WidgetOrigin => Tree.Root.RootOrigin;
        internal int RootKeyboardOffsetY { get; set; }
        internal UiPoint WidgetDrawingOrigin => new(WidgetOrigin.X, WidgetOrigin.Y + Tree.Root.RootKeyboardOffsetY);
        public UiServices? Services => Tree.Root.RootServices;
        public UiNode? Parent => Tree.Parent;
        /// <summary>Keep this bar and its children together immediately above the keyboard while editing inside it.</summary>
        public bool DockAboveKeyboard { get; set; }
        internal int InteractionRevision => Tree.InteractionRevision;
        public IReadOnlyList<UiNode> Children => Tree;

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
                    Tree.NotifyDescendants(hidden: true);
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

        public UiToolTipNode? ToolTip { get; set; }
        public UiContextMenu? ContextMenu { get; set; }
        public UiDragDropBehavior? DragDrop { get; set; }
        public bool IsDropTarget { get; private set; }
        public bool Focusable { get; set; }
        internal virtual bool FocusOnPointerDown => true;
        internal virtual bool SuppressesAncestorDragScroll => false;
        public bool IsFocused => FocusOwner != null;
        public bool IsFocusVisible { get; private set; }
        public bool IsHovered { get; private set; }

        public int ZIndex { get => Tree.ZIndex; set => Tree.ZIndex = value; }

        public UiHitTestMode HitTestMode { get; set; } = UiHitTestMode.ChildrenOnly;

        private Mask? clipMask;
        /// <summary>Local-space clip for this node, its descendants and hit testing. Null disables masking.</summary>
        public Mask? ClipMask
        {
            get => clipMask;
            set
            {
                if (clipMask == value) return;
                clipMask = value;
                InvalidateVisual();
            }
        }

        public UiLayoutSpec Layout
        {
            get
            {
                if (layout == null)
                {
                    layout = UiLayoutSpec.Size(0, 0);
                    layout.Attach(this);
                }
                return layout;
            }
            set
            {
                if (this.layout == value)
                {
                    return;
                }

                layout?.Detach(this);
                layout = value ?? UiLayoutSpec.Absolute(0f, 0f, 0f, 0f);
                layout.Attach(this);
                InvalidateMeasure();
            }
        }

        public UiNavigation Navigation { get; } = new();
        private UiLayoutState state = new();
        public UiSize DesiredSize => state.Desired;
        public UiRect Bounds => state.Bounds;
        public bool IsMeasureDirty => state.NeedsMeasure;
        public bool IsArrangeDirty => state.NeedsArrange;
        public bool IsVisualDirty => state.NeedsPaint;

        // Only containers which remeasure during arrangement opt into the assigned
        // size. Intrinsic measurement and the parent's constraint cache stay intact.
        internal UiSize ChildMeasureSize(UiSize proposed) =>
            state.UseArrangedSize ? new(Bounds.Width, Bounds.Height) : proposed;

        internal virtual UiPoint ChildMeasureOrigin => UiPoint.Zero;

        // Project ordinary anchored slots only when a descendant needs screen-relative
        // constraints. A custom parent can place a child differently during arrangement.
        internal UiTransform GetMeasureTransform()
        {
            if (!state.Measuring || state.UseArrangedSize) return GetAbsoluteTransform();
            UiSize size = state.Constraint;
            if (!float.IsFinite(size.Width) || !float.IsFinite(size.Height)) return GetAbsoluteTransform();
            UiPoint origin = Parent?.ChildMeasureOrigin ?? UiPoint.Zero;
            UiRect area = new(origin.X, origin.Y, size.Width, size.Height);
            UiRect slot = Parent == null ? area : Layout.Arrange(area, size);
            UiTransform parent = Parent?.GetMeasureTransform() ?? UiTransform.Identity;
            return parent.Translate(ParentOffset).Append(slot, ScaleX, ScaleY, ScalePivot);
        }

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
                TransformChanged();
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
                TransformChanged();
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
                TransformChanged();
            }
        }

        public Action<UiActionContext>? Pressed { get; set; }
        public Action<UiActionContext>? Activated { get; set; }
        public Func<UiActionContext, UiCommand, bool>? CommandRequested { get; set; }
        // 当前页面可解释 Start、功能键等手柄动作；模态作用域会独占自己的回调。
        public Func<UiInputRouter, GamepadCommand, bool>? GamepadCommandRequested { get; set; }
        public Func<InputGamePadState, double, bool>? GamepadAnalogRequested { get; set; }
        // 右摇杆可直接翻动当前页面指定的滚动区，无需转移焦点。
        public UiScrollViewNode? GamepadScrollTarget { get; set; }
        // 此按钮可用时，右摇杆优先激活按钮一次，不执行滚动或长按连发。
        public UiNode? GamepadRightStickActionTarget { get; set; }
        // 仅用于绘制，不占布局、不参与命中，也不改变命令绑定。
        public GamepadHint? GamepadShortcut { get; set; }
        public Func<GamepadHint?>? GamepadShortcutProvider { get; set; }
        public Func<bool>? GamepadHintsEnabled { get; set; }
        public Func<UiRect>? GamepadHintBounds { get; set; }
        public int GamepadHintIconSize { get; set; } = GamepadHintRenderer.IconSize;
        public GamepadHintPlacement GamepadHintPlacement { get; set; } = GamepadHintPlacement.Auto;
        public bool GamepadShowFocusHint { get; set; } = true;

        public GamepadHint? GetGamepadShortcut() => GamepadShortcutProvider != null ? GamepadShortcutProvider() : GamepadShortcut;
        public event Action<UiNode, bool>? FocusChanged;
        public event Action<UiNode, bool>? HoverChanged;
        public event Action<UiNode, UiPointerEvent>? PointerEventReceived;
        public event Action<UiNode, KeyCode>? KeyDownReceived;
        public event Action<UiNode, KeyCode>? KeyUpReceived;
        public event Action<UiNode, TextCharacter>? TextInputReceived;
        public void AddChild(UiNode child) => Tree.Attach(child);

        public T Add<T>(T child)
            where T : UiNode
        {
            AddChild(child);
            return child;
        }

        public bool RemoveChild(UiNode child) => Tree.Detach(child);
        public bool SetChildIndex(UiNode child, int index) => Tree.Move(child, index);
        public void ClearChildren() => Tree.Clear();

        public void InvalidateMeasure() => Invalidate(UiInvalidation.Measure);
        public void InvalidateArrange() => Invalidate(UiInvalidation.Arrange);
        public void InvalidateVisual() => Invalidate(UiInvalidation.Visual);

        private void Invalidate(UiInvalidation work)
        {
            for (var node = this; node != null; node = node.Parent) node.state.Mark(work);
        }

        internal void MarkAttached()
        {
            keyboardOffsetY = 0;
            geometry.Reset();
            state.Mark(UiInvalidation.Measure);
        }

        private void ResetGeometry()
        {
            if (!geometry.Reset()) return;
            foreach (var child in Tree) child.ResetGeometry();
        }

        private void TransformChanged()
        {
            ResetGeometry();
            InvalidateArrange();
            foreach (var child in Tree) child.InvalidateSubtree(UiInvalidation.Arrange);
        }

        internal void InvalidateSubtree(UiInvalidation work)
        {
            state.Mark(work);
            foreach (var child in Tree) child.InvalidateSubtree(work);
        }

        public void Measure(UiSize availableSize)
        {
            if (Parent == null) Tree.LayoutContext.Validate(this);
            if (!state.BeginMeasure(availableSize)) return;
            try
            {
                Tree.LayoutContext.Track(this);
                UiSize measured = MeasureSelf(availableSize);
                MeasureChildren(measured);
                state.EndMeasure(MeasureSelfAfterChildren(availableSize, measured));
            }
            catch
            {
                state.Abort();
                throw;
            }
        }

        protected virtual void MeasureChildren(UiSize availableSize)
        {
            for (int i = 0; i < Tree.Count; i++) Tree[i].Measure(availableSize);
        }

        public void Arrange(UiRect bounds)
        {
            var previous = Bounds;
            if (!state.BeginArrange(bounds)) return;
            try
            {
                if (previous != bounds)
                {
                    ResetGeometry();
                    if (previous.X != bounds.X || previous.Y != bounds.Y || ScaleX != 1 || ScaleY != 1)
                        foreach (var child in Tree) child.InvalidateSubtree(UiInvalidation.Arrange);
                }
                ArrangeChildren();
                state.EndArrange();
            }
            catch
            {
                state.Abort();
                throw;
            }
        }

        protected virtual void ArrangeChildren()
        {
            UiRect area = new(0f, 0f, Bounds.Width, Bounds.Height);
            for (int i = 0; i < Tree.Count; i++)
            {
                UiNode child = Tree[i];
                child.Arrange(child.Layout.Arrange(area, child.DesiredSize));
            }
        }

        public UiRect GetAbsoluteBounds()
        {
            geometry.Resolve(this);
            return geometry.Bounds;
        }

        protected virtual bool ContainsPoint(UiPoint point) => GetAbsoluteBounds().Contains(point);

        public UiTransform GetAbsoluteTransform()
        {
            geometry.Resolve(this);
            return geometry.Transform;
        }

        private float keyboardOffsetY;
        internal float KeyboardOffsetY
        {
            get => keyboardOffsetY;
            set
            {
                if (keyboardOffsetY == value) return;
                keyboardOffsetY = value;
                ResetGeometry();
                if (Services?.SafeAreaConstraint != null) Tree.LayoutContext.OffsetChanged(this);
                InvalidateVisual();
            }
        }

        internal UiPoint ParentOffset
        {
            get
            {
                var offset = Parent?.ChildrenRenderOffset ?? UiPoint.Zero;
                return new(offset.X, offset.Y + keyboardOffsetY);
            }
        }

        private UiPoint childrenRenderOffset;
        protected UiPoint ChildrenRenderOffset
        {
            get => childrenRenderOffset;
            set
            {
                if (childrenRenderOffset == value) return;
                childrenRenderOffset = value;
                foreach (var child in Tree) child.ResetGeometry();
                if (Services?.SafeAreaConstraint != null) Tree.LayoutContext.OffsetChanged(this);
                InvalidateVisual();
            }
        }

        /// <summary>Maps local coordinates to the parent viewport, including its scroll offset.</summary>
        public UiTransform GetParentTransform() =>
            UiTransform.Identity.Translate(ParentOffset).Append(Bounds, ScaleX, ScaleY, ScalePivot);

        public UiPoint LocalToRoot(UiPoint point) => GetAbsoluteTransform().TransformPoint(point);
        public UiPoint RootToLocal(UiPoint point) => GetAbsoluteTransform().InversePoint(point);

        /// <summary>Maps local coordinates into drawable pixels, including host and keyboard displacement.</summary>
        public UiPoint LocalToScreen(UiPoint point)
        {
            var root = LocalToRoot(point);
            var origin = WidgetDrawingOrigin;
            var pixels = ScreenTransform.LogicalToPixels(root.X + origin.X, root.Y + origin.Y);
            return new(pixels.X, pixels.Y);
        }

        private ViewportTransform ScreenTransform => Services?.Viewport.Transform ?? ViewportTransform.Identity;

        public UiPoint ScreenToLocal(double x, double y)
        {
            var point = ScreenTransform.PixelsToLogical(x, y);
            var origin = WidgetDrawingOrigin;
            return RootToLocal(new(point.X - origin.X, point.Y - origin.Y));
        }

        public Rect LocalToScreenPixels(UiRect local)
        {
            var origin = WidgetDrawingOrigin;
            var rect = LocalToAbsolute(local).Offset(origin.X, origin.Y);
            return ScreenTransform.LogicalToPixelBounds(new(rect.X, rect.Y, rect.Width, rect.Height));
        }

        public UiNode? HitTest(UiPoint point)
        {
            if (!Visible || !HitTestVisible || HitTestMode == UiHitTestMode.None || (!Enabled && HitTestMode != UiHitTestMode.Opaque))
            {
                return null;
            }

            if (!ContainsPoint(point))
            {
                return null;
            }

            if (clipMask != null)
            {
                UiTransform transform = GetAbsoluteTransform();
                UiPoint local = transform.InversePoint(point);
                if (transform.ScaleX == 0 || transform.ScaleY == 0 || clipMask.GetAlpha(local.X, local.Y) == 0) return null;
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

        public void DrawTree(DrawingContext g)
        {
            if (!Visible)
            {
                return;
            }

            UiTransform transform = clipMask == null ? default : GetAbsoluteTransform();
            using MaskScope scope = clipMask == null ? default :
                g.PushMask(clipMask, transform.OffsetX, transform.OffsetY, transform.ScaleX, transform.ScaleY);
            state.BeginPaint();
            DrawSelf(g);
            DrawChildren(g);
            if (IsDropTarget && DragDrop is { } behavior)
            {
                g.Color = behavior.HighlightColor;
                g.DrawRect(GetAbsoluteBounds().ToRect());
            }
        }

        internal void SetDropTarget(bool highlighted)
        {
            IsDropTarget = highlighted;
            InvalidateVisual();
        }

        public IEnumerable<UiNode> EnumerateDepthFirst()
        {
            yield return this;
            foreach (UiNode child in Tree)
            {
                foreach (UiNode descendant in child.EnumerateDepthFirst())
                {
                    yield return descendant;
                }
            }
        }

        public bool ContainsNode(UiNode? node)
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

        internal UiFocusManager FocusOwner { get; private set; }

        internal void SetFocusOwner(UiFocusManager owner)
        {
            bool focused = owner != null;
            if (FocusOwner == owner)
            {
                return;
            }

            FocusOwner = owner;
            if (!focused) SetFocusVisible(false);
            if (FocusOwner != owner) return;
            OnFocusChanged(focused);
            if (FocusOwner == owner) FocusChanged?.Invoke(this, focused);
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

            int revision = InteractionRevision;
            var registration = inputRouter.RootNode.RegisteredRoot?.Registration;
            bool pressed = Press(inputRouter);
            if (pressed && (revision != InteractionRevision || registration != inputRouter.RootNode.RegisteredRoot?.Registration ||
                !inputRouter.CanDispatchTo(this)))
            {
                return true;
            }

            return Activate(inputRouter) || pressed;
        }

        internal bool RouteCommand(UiInputRouter inputRouter, UiCommand command, UiNode boundary = null)
        {
            UiNode modal = inputRouter.Modal;
            var registration = inputRouter.RootNode.RegisteredRoot?.Registration;
            int revision = InteractionRevision;
            if (modal != null && !modal.ContainsNode(this)) return false;
            for (UiNode current = this; current != null; current = current.Parent)
            {
                if (current.OnCommand(inputRouter, command) || revision != InteractionRevision ||
                    registration != inputRouter.RootNode.RegisteredRoot?.Registration || modal != inputRouter.Modal ||
                    inputRouter.IsActiveRoot?.Invoke() == false)
                {
                    return true;
                }

                if (current == modal)
                {
                    // The owning layer handles dismissal, but other commands stop at the dialog.
                    return command is UiCommand.Back or UiCommand.Cancel &&
                        current.Parent is UiModalLayerNode layer && layer.OnCommand(inputRouter, command);
                }
                if (current == boundary) break;
            }

            return false;
        }

        internal bool RouteKeyDown(UiInputRouter inputRouter, KeyCode key)
        {
            UiNode modal = inputRouter.Modal;
            UiNode current = this;
            while (current != null)
            {
                current.KeyDownReceived?.Invoke(current, key);
                if (current.OnKeyDown(inputRouter, key))
                {
                    return true;
                }

                if (modal != inputRouter.Modal) return true;
                if (current == modal) break;
                current = current.Parent;
            }

            return false;
        }

        internal bool RouteKeyUp(UiInputRouter inputRouter, KeyCode key)
        {
            UiNode modal = inputRouter.Modal;
            UiNode current = this;
            while (current != null)
            {
                current.KeyUpReceived?.Invoke(current, key);
                if (current.OnKeyUp(inputRouter, key))
                {
                    return true;
                }

                if (modal != inputRouter.Modal) return true;
                if (current == modal) break;
                current = current.Parent;
            }

            return false;
        }

        internal bool RouteTextInput(UiInputRouter inputRouter, TextCharacter character)
        {
            UiNode modal = inputRouter.Modal;
            UiNode current = this;
            while (current != null)
            {
                current.TextInputReceived?.Invoke(current, character);
                if (current.OnTextInput(inputRouter, character))
                {
                    return true;
                }

                if (modal != inputRouter.Modal) return true;
                if (current == modal) break;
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
            if (CommandRequested is { } handle)
            {
                int revision = InteractionRevision;
                var registration = inputRouter.RootNode.RegisteredRoot?.Registration;
                if (handle(new UiActionContext(inputRouter, this), command) || revision != InteractionRevision ||
                    registration != inputRouter.RootNode.RegisteredRoot?.Registration || !inputRouter.CanDispatchTo(this))
                {
                    return true;
                }
            }

            if (command == UiCommand.Activate)
            {
                return PressAndActivate(inputRouter);
            }

            return false;
        }

        /// <summary>Reports fonts whose metric changes require this node to be measured again.</summary>
        protected internal virtual void CollectLayoutFonts(Action<Font> collect) { }

        protected virtual UiSize MeasureSelf(UiSize availableSize) => Layout.ResolveMeasureSize(availableSize);

        protected virtual UiSize MeasureSelfAfterChildren(UiSize availableSize, UiSize measuredSize)
        {
            return measuredSize;
        }

        protected virtual void DrawSelf(DrawingContext g)
        {
        }

        internal virtual void UpdateTime(double now)
        {
        }

        protected virtual bool ClipChildren => false;
        internal bool ClipsDescendants => ClipChildren;

        protected virtual void DrawChildren(DrawingContext g)
        {
            if (!ClipChildren)
            {
                DrawOrderedChildren(g);
                return;
            }
            using var scope = g.Borrow();
            scope.Graphics.ClipRect(GetAbsoluteBounds().ToFRect());
            DrawOrderedChildren(scope.Graphics);
        }

        private void DrawOrderedChildren(DrawingContext g)
        {
            foreach (UiNode child in Tree.PaintOrder)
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

        public virtual void OnUnreachable() => Tree.NotifyDescendants(hidden: false);

        internal void NotifyHidden() => OnHiddenFromTree();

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

        protected void DrawText(DrawingContext g, Font? font, string? text, Color color, UiPoint localBaseline, float horizontalScale = 1f)
            => DrawText(g, font, text, color, localBaseline, horizontalScale, 1f);

        protected void DrawText(DrawingContext g, Font? font, string? text, Color color, UiPoint localBaseline, float horizontalScale, float verticalScale, bool? rightToLeft = null)
        {
            if (font != null && !string.IsNullOrEmpty(text))
                DrawText(g, rightToLeft.HasValue ? font.PrepareRun(text, rightToLeft, 0) : PrepareParagraph(font, text),
                    color, localBaseline, horizontalScale, verticalScale);
        }

        private protected void DrawText(DrawingContext g, PreparedTextRun? run, Color color, UiPoint localBaseline,
            float horizontalScale = 1, float verticalScale = 1, int layer = -1)
        {
            UiTransform transform = GetAbsoluteTransform();
            if (run == null || transform.ScaleX <= 0 || transform.ScaleY <= 0) return;
            UiPoint screen = transform.TransformPoint(localBaseline);
            g.Font = run.Font;
            g.Color = color;
            g.DrawPreparedRun(run, screen.X, screen.Y, transform.ScaleX * horizontalScale, transform.ScaleY * verticalScale, layer);
        }

        protected void DrawCenteredText(DrawingContext g, Font? font, string? text, Color color, UiPoint localCenterBaseline, float horizontalScale = 1f)
        {
            if (font == null || string.IsNullOrEmpty(text) || horizontalScale <= 0f)
            {
                return;
            }

            var run = PrepareParagraph(font, text);
            float textX = localCenterBaseline.X - run.Width * horizontalScale * 0.5f;
            DrawText(g, run, color, new UiPoint(textX, localCenterBaseline.Y), horizontalScale);
        }

        protected UiPoint LocalToAbsolute(UiPoint point) => LocalToRoot(point);
        protected UiRect LocalToAbsolute(UiRect rect) => GetAbsoluteTransform().TransformRect(rect);
        protected UiPoint AbsoluteToLocal(UiPoint point) => RootToLocal(point);

        protected virtual UiNode? HitTestChildren(UiPoint point)
        {
            var orderedChildren = Tree.PaintOrder;
            for (int i = orderedChildren.Length - 1; i >= 0; i--)
            {
                UiNode childHit = orderedChildren[i].HitTest(point);
                if (childHit != null)
                {
                    return childHit;
                }
            }

            return null;
        }

        protected IReadOnlyList<UiNode> GetChildrenInZOrder() => Tree.PaintOrder;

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
