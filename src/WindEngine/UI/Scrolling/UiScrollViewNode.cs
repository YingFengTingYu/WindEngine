using WindEngine.Input;
using System;
using WindEngine.UI.Containers;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Scrolling
{
    public class UiScrollViewNode : UiPanelNode
    {
        private readonly UiScrollMotion motion = new();
        private const float WheelVelocityMultiplier = 4f;
        private UiSize contentSize = UiSize.Zero;
        private (UiPointerKind Kind, int Id)? dragPointer;
        private UiPoint dragStartPosition;
        private UiPoint dragStartScrollOffset;
        private float scrollX;
        private float scrollY;
        private float keyboardInset;
        private float? scrollBeforeKeyboard;
        private UiSize viewportSize = UiSize.Zero;
        public UiScrollViewNode()
        {
            HitTestMode = UiHitTestMode.SelfAndChildren;
        }

        public float ScrollX => this.scrollX;
        public float ScrollY => this.scrollY;
        public UiSize ContentSize => this.contentSize;
        public UiSize ViewportSize => new(viewportSize.Width, Math.Max(0, viewportSize.Height - keyboardInset));
        public UiThickness FocusBringIntoViewMargin { get; set; } = new(6f);
        public float WheelScrollAmount { get; set; } = 42f;
        /// <summary>Pass wheel events to ancestors at a scroll boundary. Drag capture is independent.</summary>
        public bool ScrollChainingEnabled { get; set; } = true;
        public bool AllowPointerDragScroll { get; set; } = true;
        public float DragScrollThreshold { get; set; } = 6f;
        public float TouchDragScrollThreshold { get; set; } = 12f;
        public bool InertiaEnabled { get; set; } = true;
        public bool BounceEnabled { get; set; } = true;
        public float SpringStrength { get; set; } = 0.1f;
        public float ScrollTargetSpringOverride { get; set; }

        public event Action<UiScrollViewNode>? ScrollChanged;
        public void SetScrollOffset(float x, float y)
        {
            StopScrollMomentum();
            SetScrollOffsetInternal(x, y, true, true);
        }

        public void SetScrollOffset(float x, float y, bool animated)
        {
            if (!animated)
            {
                SetScrollOffset(x, y);
                return;
            }

            motion.Seek(new(ScrollX, ScrollY), new(
                Clamp(float.IsFinite(x) ? x : 0f, 0f, GetMaxScrollX()),
                Clamp(float.IsFinite(y) ? y : 0f, 0f, GetMaxScrollY())));
        }

        public void ScrollBy(float x, float y)
        {
            SetScrollOffset(ScrollX + x, ScrollY + y);
        }

        public bool ScrollWheel(int wheelDelta, UiOrientation orientation = UiOrientation.Vertical)
        {
            if (wheelDelta == 0 || !HasScrollRange(orientation))
            {
                return false;
            }

            float wheelSteps = wheelDelta / (float)InputMouseState.WheelDeltaPerStep;
            float scrollAmount = -wheelSteps * (InertiaEnabled ? Math.Max(0f, WheelScrollAmount) : WheelScrollAmount);
            if (scrollAmount == 0f || !float.IsFinite(scrollAmount)) return !ScrollChainingEnabled;

            // An impulse moves the view on the next physics step. Decide who owns this event first.
            if (ScrollChainingEnabled && !CanScrollInDirection(orientation, scrollAmount) && !CanBounceWheel(orientation))
            {
                return false;
            }

            if (InertiaEnabled)
            {
                motion.Impulse(orientation, scrollAmount * WheelVelocityMultiplier);
            }
            else if (orientation == UiOrientation.Horizontal)
            {
                ScrollBy(scrollAmount, 0f);
            }
            else
            {
                ScrollBy(0f, scrollAmount);
            }

            return true;
        }

        private bool CanBounceWheel(UiOrientation orientation)
        {
            if (!InertiaEnabled || !BounceEnabled) return false;

            // Only the outermost scrollable view on this axis gets an outward impulse.
            for (var node = Parent; node != null; node = node.Parent)
            {
                if (node is UiScrollViewNode view && view.HasScrollRange(orientation)) return false;
            }
            return true;
        }

        public void ScrollToTop()
        {
            ScrollToTop(false);
        }

        public void ScrollToTop(bool animated)
        {
            SetScrollOffset(ScrollX, 0f, animated);
        }

        public void ScrollToBottom()
        {
            ScrollToBottom(false);
        }

        public void ScrollToBottom(bool animated)
        {
            SetScrollOffset(ScrollX, GetMaxScrollY(), animated);
        }

        public void BringIntoView(UiNode? node)
        {
            BringIntoView(node, FocusBringIntoViewMargin);
        }

        public void BringIntoView(UiNode? node, UiThickness margin)
        {
            if (node == null || node == this || !ContainsNode(node))
            {
                return;
            }

            UiRect viewportBounds = GetAbsoluteBounds();
            UiRect targetBounds = node.GetAbsoluteBounds();
            UiTransform transform = GetAbsoluteTransform();
            float deltaX = GetScrollDelta(targetBounds.Left, targetBounds.Right, viewportBounds.Left + margin.Left, viewportBounds.Right - margin.Right);
            float deltaY = GetScrollDelta(targetBounds.Top, targetBounds.Bottom, viewportBounds.Top + margin.Top, viewportBounds.Bottom - margin.Bottom);
            var local = transform.InverseVector(new(deltaX, deltaY));
            if (local != UiPoint.Zero) ScrollBy(local.X, local.Y);
        }

        protected internal override bool OnPointerEvent(UiInputRouter inputRouter, UiPointerEvent e)
        {
            if (e.Phase == UiPointerPhase.Wheel)
            {
                bool vertical = ScrollWheel(e.WheelDelta);
                bool horizontal = ScrollWheel(-e.HorizontalWheelDelta, UiOrientation.Horizontal);
                return vertical || horizontal || base.OnPointerEvent(inputRouter, e);
            }

            var pointer = (e.Kind, e.PointerId);
            if (e.Phase == UiPointerPhase.Down && e.Button == UiPointerButton.Primary && CanStartPointerDragScroll())
            {
                if (!inputRouter.IsPointerDragScrollPending(pointer))
                {
                    BeginPointerDragScroll(pointer, e.Position, e.TimestampSeconds);
                }

                return true;
            }

            if (this.dragPointer != pointer)
            {
                return base.OnPointerEvent(inputRouter, e);
            }

            switch (e.Phase)
            {
                case UiPointerPhase.Move:
                    UpdatePointerDragScroll(e.Position, e.TimestampSeconds);
                    return true;
                case UiPointerPhase.Up:
                    EndPointerDragScroll(false);
                    return true;
                case UiPointerPhase.Cancel:
                    EndPointerDragScroll(true);
                    return true;
                default:
                    return base.OnPointerEvent(inputRouter, e);
            }
        }

        protected override void ArrangeChildren()
        {
            UiRect contentBounds = new(0f, 0f, Bounds.Width, Bounds.Height);
            float measuredContentWidth = Bounds.Width;
            float measuredContentHeight = Bounds.Height;
            foreach (UiNode child in Children)
            {
                if (!child.Visible)
                {
                    continue;
                }

                UiRect childBounds = child.Layout.Arrange(contentBounds, child.DesiredSize);
                measuredContentWidth = Math.Max(measuredContentWidth, childBounds.Right);
                measuredContentHeight = Math.Max(measuredContentHeight, childBounds.Bottom);
                child.Arrange(childBounds);
            }

            SetContentMetrics(new UiSize(Math.Max(0f, measuredContentWidth), Math.Max(0f, measuredContentHeight)), new UiSize(Math.Max(0f, Bounds.Width), Math.Max(0f, Bounds.Height)));
        }

        protected override bool ClipChildren => true;

        protected internal override bool OnCommand(UiInputRouter inputRouter, UiCommand command)
        {
            switch (command)
            {
                case UiCommand.PageUp:
                    ScrollBy(0f, -GetPageScrollAmount());
                    return true;
                case UiCommand.PageDown:
                    ScrollBy(0f, GetPageScrollAmount());
                    return true;
                default:
                    return base.OnCommand(inputRouter, command);
            }
        }

        protected override void OnDescendantFocused(UiInputRouter inputRouter, UiNode focusedNode)
        {
            BringIntoView(focusedNode);
        }

        public override void OnUnreachable()
        {
            this.dragPointer = null;
            StopScrollMomentum();
            RestoreKeyboardScroll();
            base.OnUnreachable();
        }

        // Keyboard coverage changes the scroll range, not the layout of bottom-anchored children.
        // Recalculate from the original scroll position so a shrinking keyboard can give space back.
        internal float KeyboardScrollY => (scrollY - (scrollBeforeKeyboard ?? scrollY)) * GetAbsoluteTransform().ScaleY;

        internal void RevealAboveKeyboard(UiRect target, float top, float bottom, float margin, bool extendRange)
        {
            float scale = GetAbsoluteTransform().ScaleY;
            if (scale <= 0 || dragPointer != null) return;
            UiRect view = GetAbsoluteBounds();
            float visibleTop = Math.Max(view.Top, top);
            float padding = Math.Clamp((bottom - visibleTop - target.Height) / 2, 0, margin);
            float limit = Math.Min(view.Bottom, Math.Max(visibleTop + target.Height, bottom - padding));
            float inset = extendRange ? (view.Bottom - limit) / scale : 0;
            float original = scrollBeforeKeyboard ?? ScrollY;
            float min = ScrollY + (target.Bottom - limit) / scale;
            float max = ScrollY + (target.Top - visibleTop) / scale;
            ApplyKeyboardScroll(inset, Math.Clamp(original, min, Math.Max(min, max)), original);
        }

        internal void RestoreKeyboardScroll()
        {
            if (keyboardInset != 0 || scrollBeforeKeyboard.HasValue)
                ApplyKeyboardScroll(0, scrollBeforeKeyboard ?? ScrollY, null);
        }

        private void ApplyKeyboardScroll(float inset, float y, float? original)
        {
            bool changed = keyboardInset != inset;
            keyboardInset = inset;
            y = Math.Clamp(y, 0, GetMaxScrollY());
            if (Math.Abs(scrollY - y) > .001f)
            {
                StopScrollMomentum();
                SetScrollOffsetInternal(scrollX, y, false, false);
                changed = true;
            }
            scrollBeforeKeyboard = scrollY == original ? null : original;
            if (changed) ScrollChanged?.Invoke(this);
        }

        internal bool CanStartPointerDragScroll()
        {
            return this.dragPointer == null && AllowPointerDragScroll && (CanDragScrollX() || CanDragScrollY());
        }

        internal bool CanDragScrollX()
        {
            return GetMaxScrollX() > 0f;
        }

        internal bool CanDragScrollY()
        {
            return GetMaxScrollY() > 0f;
        }

        internal bool HasScrollRange(UiOrientation orientation) =>
            orientation == UiOrientation.Horizontal ? CanDragScrollX() : CanDragScrollY();

        internal bool CanScrollInDirection(UiOrientation orientation, float delta)
        {
            bool horizontal = orientation == UiOrientation.Horizontal;
            float offset = horizontal ? ScrollX : ScrollY;
            float maximum = horizontal ? GetMaxScrollX() : GetMaxScrollY();
            return delta < 0f ? offset > 0f : offset < maximum;
        }

        internal void BeginPointerDragScroll((UiPointerKind Kind, int Id) pointer, UiPoint position, double timestampSeconds)
        {
            this.dragPointer = pointer;
            this.dragStartPosition = RootToLocal(position);
            this.dragStartScrollOffset = new UiPoint(ScrollX, ScrollY);
            motion.StartDrag(timestampSeconds);
        }

        internal void StopScrollMomentum() => motion.Stop();

        internal void UpdateScrollPhysics()
        {
            if (!Visible || !Enabled || this.dragPointer != null)
            {
                return;
            }

            var next = motion.Step(ScrollX, ScrollY, GetMaxScrollX(), GetMaxScrollY(),
                InertiaEnabled, BounceEnabled, SpringStrength, ScrollTargetSpringOverride);
            SetScrollOffsetInternal(next.X, next.Y, true, false);
        }

        private void EndPointerDragScroll(bool canceled)
        {
            this.dragPointer = null;
            if (canceled || !InertiaEnabled)
            {
                StopScrollMomentum();
            }
        }

        private void UpdatePointerDragScroll(UiPoint position, double timestampSeconds)
        {
            position = RootToLocal(position);
            float nextX = CanDragScrollX() ? GetDraggedOffset(this.dragStartScrollOffset.X - (position.X - this.dragStartPosition.X), GetMaxScrollX()) : ScrollX;
            float nextY = CanDragScrollY() ? GetDraggedOffset(this.dragStartScrollOffset.Y - (position.Y - this.dragStartPosition.Y), GetMaxScrollY()) : ScrollY;
            float movedX = nextX - ScrollX;
            float movedY = nextY - ScrollY;
            bool sampleX = nextX >= 0f && nextX <= GetMaxScrollX();
            bool sampleY = nextY >= 0f && nextY <= GetMaxScrollY();
            SetScrollOffsetInternal(nextX, nextY, true, false);
            motion.SampleDragVelocity(movedX, movedY, sampleX, sampleY, timestampSeconds);
        }

        private float GetDraggedOffset(float desiredOffset, float maximum)
        {
            if (!BounceEnabled)
            {
                return Clamp(desiredOffset, 0f, maximum);
            }

            if (desiredOffset < 0f)
            {
                return desiredOffset * 0.5f;
            }

            if (desiredOffset > maximum)
            {
                return maximum + ((desiredOffset - maximum) * 0.5f);
            }

            return desiredOffset;
        }

        protected void SetContentMetrics(UiSize nextContentSize, UiSize nextViewportSize)
        {
            bool changed = this.contentSize != nextContentSize || this.viewportSize != nextViewportSize;
            this.contentSize = nextContentSize;
            this.viewportSize = nextViewportSize;
            motion.LimitTarget(GetMaxScrollX(), GetMaxScrollY());

            bool scrollChanged = SetScrollOffsetInternal(ScrollX, ScrollY, false, !BounceEnabled);
            if (changed || scrollChanged)
            {
                ScrollChanged?.Invoke(this);
            }
        }

        private bool SetScrollOffsetInternal(float x, float y, bool notify, bool clampToBounds)
        {
            float nextX = float.IsFinite(x) ? x : 0f;
            float nextY = float.IsFinite(y) ? y : 0f;
            if (clampToBounds)
            {
                nextX = Clamp(nextX, 0f, GetMaxScrollX());
                nextY = Clamp(nextY, 0f, GetMaxScrollY());
            }

            if (this.scrollX == nextX && this.scrollY == nextY)
            {
                return false;
            }

            // An explicit vertical scroll supersedes the automatic adjustment.
            if (this.scrollY != nextY) scrollBeforeKeyboard = null;
            this.scrollX = nextX;
            this.scrollY = nextY;
            ChildrenRenderOffset = new(-nextX, -nextY);
            if (notify)
            {
                ScrollChanged?.Invoke(this);
            }

            return true;
        }

        private float GetMaxScrollX()
        {
            return Math.Max(0f, ContentSize.Width - ViewportSize.Width);
        }

        private float GetMaxScrollY()
        {
            return Math.Max(0f, ContentSize.Height - ViewportSize.Height);
        }

        private float GetPageScrollAmount()
        {
            return Math.Max(WheelScrollAmount, ViewportSize.Height * 0.85f);
        }

        private static float GetScrollDelta(float targetStart, float targetEnd, float viewportStart, float viewportEnd)
        {
            if (targetStart < viewportStart)
            {
                return targetStart - viewportStart;
            }

            if (targetEnd > viewportEnd)
            {
                return targetEnd - viewportEnd;
            }

            return 0f;
        }

        private static float Clamp(float value, float minimum, float maximum)
        {
            return Math.Min(maximum, Math.Max(minimum, value));
        }
    }
}
