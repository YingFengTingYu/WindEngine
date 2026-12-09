using System;

namespace WindEngine.UI
{
    public class UiScrollViewNode : UiPanelNode
    {
        private const float MomentumFriction = 0.975f;
        private const float MaximumWheelVelocity = 1600f;
        private const float OverscrollFriction = 0.85f;
        private const float PhysicsStepSeconds = 0.01f;
        private const float StopDistance = 0.01f;
        private const float StopVelocity = 0.1f;
        private const float TargetSpringStrength = 0.1f;
        private const float VelocitySampleWindowSeconds = 0.1f;
        private const float WheelVelocityMultiplier = 4f;
        private UiSize contentSize = UiSize.Zero;
        private float dragPendingDeltaX;
        private float dragPendingDeltaY;
        private (UiPointerKind Kind, int Id)? dragPointer;
        private UiPoint dragStartPosition;
        private UiPoint dragStartScrollOffset;
        private double dragVelocityTimestamp = double.NaN;
        private bool seekScrollTarget;
        private float scrollVelocityX;
        private float scrollVelocityY;
        private float scrollTargetX;
        private float scrollTargetY;
        private float scrollX;
        private float scrollY;
        private UiSize viewportSize = UiSize.Zero;
        public UiScrollViewNode()
        {
            HitTestMode = UiHitTestMode.SelfAndChildren;
        }

        public float ScrollX => this.scrollX;
        public float ScrollY => this.scrollY;
        public UiSize ContentSize => this.contentSize;
        public UiSize ViewportSize => this.viewportSize;
        public UiThickness FocusBringIntoViewMargin { get; set; } = new(6f);
        public float WheelScrollAmount { get; set; } = 42f;
        public bool AllowPointerDragScroll { get; set; } = true;
        public float DragScrollThreshold { get; set; } = 6f;
        public float TouchDragScrollThreshold { get; set; } = 12f;
        public bool InertiaEnabled { get; set; } = true;
        public bool BounceEnabled { get; set; } = true;
        public float SpringStrength { get; set; } = 0.1f;
        public float ScrollTargetSpringOverride { get; set; }

        public event Action<UiScrollViewNode> ScrollChanged;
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

            StopScrollMomentum();
            this.scrollTargetX = Clamp(float.IsFinite(x) ? x : 0f, 0f, GetMaxScrollX());
            this.scrollTargetY = Clamp(float.IsFinite(y) ? y : 0f, 0f, GetMaxScrollY());
            this.seekScrollTarget = ScrollX != this.scrollTargetX || ScrollY != this.scrollTargetY;
        }

        public void ScrollBy(float x, float y)
        {
            SetScrollOffset(ScrollX + x, ScrollY + y);
        }

        public bool ScrollWheel(int wheelDelta, UiOrientation orientation = UiOrientation.Vertical)
        {
            if (wheelDelta == 0 || (orientation == UiOrientation.Horizontal ? !CanDragScrollX() : !CanDragScrollY()))
            {
                return false;
            }

            this.seekScrollTarget = false;
            float wheelSteps = wheelDelta / (float)InputMouseState.WheelDeltaPerStep;
            float scrollAmount = -wheelSteps * WheelScrollAmount;
            if (!InertiaEnabled)
            {
                if (orientation == UiOrientation.Horizontal)
                {
                    ScrollBy(scrollAmount, 0f);
                }
                else
                {
                    ScrollBy(0f, scrollAmount);
                }

                return true;
            }

            float velocityImpulse = -wheelSteps * Math.Max(0f, WheelScrollAmount) * WheelVelocityMultiplier;
            if (orientation == UiOrientation.Horizontal)
            {
                this.scrollVelocityX = Clamp(this.scrollVelocityX + velocityImpulse, -MaximumWheelVelocity, MaximumWheelVelocity);
            }
            else
            {
                this.scrollVelocityY = Clamp(this.scrollVelocityY + velocityImpulse, -MaximumWheelVelocity, MaximumWheelVelocity);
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

        public void BringIntoView(UiNode node)
        {
            BringIntoView(node, FocusBringIntoViewMargin);
        }

        public void BringIntoView(UiNode node, UiThickness margin)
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
            float localDeltaX = transform.ScaleX == 0f ? 0f : deltaX / transform.ScaleX;
            float localDeltaY = transform.ScaleY == 0f ? 0f : deltaY / transform.ScaleY;
            if (localDeltaX != 0f || localDeltaY != 0f)
            {
                ScrollBy(localDeltaX, localDeltaY);
            }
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

        protected override UiPoint GetChildrenRenderOffset()
        {
            return new UiPoint(-ScrollX, -ScrollY);
        }

        protected override void DrawChildren(Graphics g)
        {
            Graphics clippedGraphics = Graphics.GetNew(g);
            clippedGraphics.ClipRect(GetAbsoluteBounds().ToFRect());
            base.DrawChildren(clippedGraphics);
            clippedGraphics.PrepareForReuse();
        }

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
            base.OnUnreachable();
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

        internal bool CanMoveDragScroll(UiOrientation orientation, float delta)
        {
            bool horizontal = orientation == UiOrientation.Horizontal;
            float offset = horizontal ? ScrollX : ScrollY;
            float maximum = horizontal ? GetMaxScrollX() : GetMaxScrollY();
            return delta < 0f ? offset > 0f : offset < maximum;
        }

        internal void BeginPointerDragScroll((UiPointerKind Kind, int Id) pointer, UiPoint position, double timestampSeconds)
        {
            this.dragPointer = pointer;
            this.dragStartPosition = position;
            this.dragStartScrollOffset = new UiPoint(ScrollX, ScrollY);
            this.dragVelocityTimestamp = timestampSeconds;
            this.dragPendingDeltaX = 0f;
            this.dragPendingDeltaY = 0f;
            StopScrollMomentum();
        }

        internal void StopScrollMomentum()
        {
            this.seekScrollTarget = false;
            this.scrollVelocityX = 0f;
            this.scrollVelocityY = 0f;
        }

        internal void UpdateScrollPhysics()
        {
            if (!Visible || !Enabled || this.dragPointer != null)
            {
                return;
            }

            if (this.seekScrollTarget)
            {
                float spring = ScrollTargetSpringOverride == 0f ? TargetSpringStrength : Clamp(ScrollTargetSpringOverride, 0f, 1f);
                float nextTargetX = UpdateScrollTargetAxis(ScrollX, this.scrollTargetX, spring, out bool reachedX);
                float nextTargetY = UpdateScrollTargetAxis(ScrollY, this.scrollTargetY, spring, out bool reachedY);
                this.seekScrollTarget = !reachedX || !reachedY;
                SetScrollOffsetInternal(nextTargetX, nextTargetY, true, true);
                return;
            }

            float nextX = UpdateScrollAxis(ScrollX, ref this.scrollVelocityX, GetMaxScrollX());
            float nextY = UpdateScrollAxis(ScrollY, ref this.scrollVelocityY, GetMaxScrollY());
            SetScrollOffsetInternal(nextX, nextY, true, false);
        }

        private void EndPointerDragScroll(bool canceled)
        {
            this.dragPointer = null;
            this.dragVelocityTimestamp = double.NaN;
            this.dragPendingDeltaX = 0f;
            this.dragPendingDeltaY = 0f;
            if (canceled || !InertiaEnabled)
            {
                StopScrollMomentum();
            }
        }

        private void UpdatePointerDragScroll(UiPoint position, double timestampSeconds)
        {
            float nextX = CanDragScrollX() ? GetDraggedOffset(this.dragStartScrollOffset.X - (position.X - this.dragStartPosition.X), GetMaxScrollX()) : ScrollX;
            float nextY = CanDragScrollY() ? GetDraggedOffset(this.dragStartScrollOffset.Y - (position.Y - this.dragStartPosition.Y), GetMaxScrollY()) : ScrollY;
            float movedX = nextX - ScrollX;
            float movedY = nextY - ScrollY;
            bool sampleX = nextX >= 0f && nextX <= GetMaxScrollX();
            bool sampleY = nextY >= 0f && nextY <= GetMaxScrollY();
            SetScrollOffsetInternal(nextX, nextY, true, false);
            SampleDragVelocity(movedX, movedY, sampleX, sampleY, timestampSeconds);
        }

        private void SampleDragVelocity(float movedX, float movedY, bool sampleX, bool sampleY, double timestampSeconds)
        {
            if (!sampleX)
            {
                this.scrollVelocityX = 0f;
                this.dragPendingDeltaX = 0f;
            }
            else
            {
                this.dragPendingDeltaX += movedX;
            }

            if (!sampleY)
            {
                this.scrollVelocityY = 0f;
                this.dragPendingDeltaY = 0f;
            }
            else
            {
                this.dragPendingDeltaY += movedY;
            }

            double elapsedSeconds = timestampSeconds - this.dragVelocityTimestamp;
            if (!double.IsFinite(elapsedSeconds) || elapsedSeconds <= 0.0)
            {
                return;
            }

            float blend = (float)Math.Min(1.0, elapsedSeconds / VelocitySampleWindowSeconds);
            if (sampleX)
            {
                float sampledVelocityX = this.dragPendingDeltaX / (float)elapsedSeconds;
                this.scrollVelocityX = (blend * sampledVelocityX) + ((1f - blend) * this.scrollVelocityX);
            }

            if (sampleY)
            {
                float sampledVelocityY = this.dragPendingDeltaY / (float)elapsedSeconds;
                this.scrollVelocityY = (blend * sampledVelocityY) + ((1f - blend) * this.scrollVelocityY);
            }

            this.dragPendingDeltaX = 0f;
            this.dragPendingDeltaY = 0f;
            this.dragVelocityTimestamp = timestampSeconds;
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

        private float UpdateScrollAxis(float offset, ref float velocity, float maximum)
        {
            if (!InertiaEnabled)
            {
                velocity = 0f;
                return Clamp(offset, 0f, maximum);
            }

            if (Math.Abs(velocity) < StopVelocity)
            {
                velocity = 0f;
            }
            else
            {
                bool movingPastStart = offset <= 0f && velocity < 0f;
                bool movingPastEnd = offset >= maximum && velocity > 0f;
                bool overscrolled = offset < 0f || offset > maximum;
                offset += velocity * PhysicsStepSeconds;
                velocity *= overscrolled || movingPastStart || movingPastEnd ? OverscrollFriction : MomentumFriction;
            }

            if (!BounceEnabled)
            {
                float clampedOffset = Clamp(offset, 0f, maximum);
                if (clampedOffset != offset)
                {
                    velocity = 0f;
                }

                return clampedOffset;
            }

            float target = offset < 0f ? 0f : maximum;
            if (offset < 0f || offset > maximum)
            {
                float spring = Clamp(SpringStrength, 0f, 1f);
                offset += spring * (target - offset);
                if (Math.Abs(target - offset) < StopDistance && Math.Abs(velocity) < 1f)
                {
                    offset = target;
                    velocity = 0f;
                }
            }

            return offset;
        }

        private static float UpdateScrollTargetAxis(float offset, float target, float spring, out bool reached)
        {
            if (Math.Abs(target - offset) < StopDistance)
            {
                reached = true;
                return target;
            }

            reached = false;
            return offset + (spring * (target - offset));
        }

        protected void SetContentMetrics(UiSize nextContentSize, UiSize nextViewportSize)
        {
            bool changed = this.contentSize != nextContentSize || this.viewportSize != nextViewportSize;
            this.contentSize = nextContentSize;
            this.viewportSize = nextViewportSize;
            if (this.seekScrollTarget)
            {
                this.scrollTargetX = Clamp(this.scrollTargetX, 0f, GetMaxScrollX());
                this.scrollTargetY = Clamp(this.scrollTargetY, 0f, GetMaxScrollY());
            }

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

            this.scrollX = nextX;
            this.scrollY = nextY;
            InvalidateVisual();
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
