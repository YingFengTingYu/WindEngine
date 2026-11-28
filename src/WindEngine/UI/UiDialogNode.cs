using System;

namespace WindEngine.UI
{
    public class UiDialogNode : UiPanelNode
    {
        private const int NoPointerCapture = int.MinValue;
        private int draggingPointerId = NoPointerCapture;
        private UiPoint previousDragPosition = UiPoint.Zero;
        private string title = string.Empty;
        public UiDialogNode()
        {
            HitTestMode = UiHitTestMode.SelfAndChildren;
            Navigation.IsFocusScope = true;
            Navigation.TrapFocus = true;
        }

        public string Title
        {
            get => this.title;
            set
            {
                string newValue = value ?? string.Empty;
                if (this.title == newValue)
                {
                    return;
                }

                this.title = newValue;
                InvalidateVisual();
            }
        }

        public override AccessibilityInfo GetAccessibilityInfo()
        {
            return AccessibilityInfoProvider?.Invoke() ?? new AccessibilityInfo(string.IsNullOrEmpty(AccessibleName) ? Title : AccessibleName, AccessibilityRole.Dialog, Description: AccessibleDescription);
        }

        public bool TrapFocus { get => Navigation.TrapFocus; set => Navigation.TrapFocus = value; }
        public UiNode DefaultFocus { get => Navigation.DefaultFocus; set => Navigation.DefaultFocus = value; }
        public bool DragEnabled { get; set; } = true;
        public float DragRegionLeft { get; set; }
        public float DragRegionTop { get; set; }
        public float? DragRegionWidth { get; set; }
        public float DragRegionHeight { get; set; } = 64f;
        public UiHorizontalAlignment DragRegionHorizontalAlignment { get; set; } = UiHorizontalAlignment.Left;
        public bool KeepInsideParentBounds { get; set; } = true;
        public Action<UiActionContext> AcceptRequested { get; set; }
        public Action<UiActionContext> BackRequested { get; set; }
        public Action<UiActionContext> CancelRequested { get; set; }
        // Returns how much the input coordinate origin moved after applying the drag.
        public Func<UiPoint, UiPoint> DragDeltaRequested { get; set; }

        protected internal override bool OnPointerEvent(UiInputRouter inputRouter, UiPointerEvent e)
        {
            switch (e.Phase)
            {
                case UiPointerPhase.Down:
                    if (CanBeginDrag(e))
                    {
                        this.draggingPointerId = e.PointerId;
                        this.previousDragPosition = e.Position;
                        return true;
                    }

                    return base.OnPointerEvent(inputRouter, e);
                case UiPointerPhase.Move:
                    if (this.draggingPointerId == e.PointerId)
                    {
                        UiPoint requestedDelta = new(e.Position.X - this.previousDragPosition.X, e.Position.Y - this.previousDragPosition.Y);
                        UiPoint originDelta = MoveBy(requestedDelta);
                        this.previousDragPosition = new UiPoint(e.Position.X - originDelta.X, e.Position.Y - originDelta.Y);
                        return true;
                    }

                    return base.OnPointerEvent(inputRouter, e);
                case UiPointerPhase.Up:
                case UiPointerPhase.Cancel:
                    if (this.draggingPointerId == e.PointerId)
                    {
                        this.draggingPointerId = NoPointerCapture;
                        return true;
                    }

                    return base.OnPointerEvent(inputRouter, e);
                default:
                    return base.OnPointerEvent(inputRouter, e);
            }
        }

        protected internal override bool OnCommand(UiInputRouter inputRouter, UiCommand command)
        {
            if (command == UiCommand.Activate && AcceptRequested != null)
            {
                AcceptRequested(new UiActionContext(inputRouter, this));
                return true;
            }

            if (command == UiCommand.Back && BackRequested != null)
            {
                BackRequested(new UiActionContext(inputRouter, this));
                return true;
            }

            if (command == UiCommand.Cancel && CancelRequested != null)
            {
                CancelRequested(new UiActionContext(inputRouter, this));
                return true;
            }

            return base.OnCommand(inputRouter, command);
        }

        private bool CanBeginDrag(UiPointerEvent e)
        {
            return DragEnabled && e.Button is UiPointerButton.Primary or UiPointerButton.None && e.Phase == UiPointerPhase.Down && GetDragRegion().Contains(e.Position);
        }

        private UiRect GetDragRegion()
        {
            UiRect bounds = GetAbsoluteBounds();
            UiTransform transform = GetAbsoluteTransform();
            float scaleX = Math.Abs(transform.ScaleX);
            float scaleY = Math.Abs(transform.ScaleY);
            float localWidth = DragRegionWidth ?? Bounds.Width;
            float localX = DragRegionHorizontalAlignment switch
            {
                UiHorizontalAlignment.Center => (Bounds.Width - localWidth) * 0.5f,
                UiHorizontalAlignment.Right => Bounds.Width - localWidth - DragRegionLeft,
                _ => DragRegionLeft
            };
            return new UiRect(bounds.X + (localX * scaleX), bounds.Y + (DragRegionTop * scaleY), localWidth * scaleX, DragRegionHeight * scaleY);
        }

        private UiPoint MoveBy(UiPoint screenDelta)
        {
            if (DragDeltaRequested != null)
            {
                return DragDeltaRequested(screenDelta);
            }

            UiPoint clampedDelta = ClampScreenDelta(screenDelta);
            UiTransform parentTransform = Parent?.GetAbsoluteTransform() ?? UiTransform.Identity;
            float parentScaleX = Math.Abs(parentTransform.ScaleX) > 0.0001f ? parentTransform.ScaleX : 1f;
            float parentScaleY = Math.Abs(parentTransform.ScaleY) > 0.0001f ? parentTransform.ScaleY : 1f;
            Layout.Offset = new UiPoint(Layout.Offset.X + (clampedDelta.X / parentScaleX), Layout.Offset.Y + (clampedDelta.Y / parentScaleY));
            InvalidateArrange();
            return UiPoint.Zero;
        }

        private UiPoint ClampScreenDelta(UiPoint delta)
        {
            if (!KeepInsideParentBounds || Parent == null)
            {
                return delta;
            }

            UiRect parentBounds = Parent.GetAbsoluteBounds();
            UiRect bounds = GetAbsoluteBounds();
            float clampedX = delta.X;
            float clampedY = delta.Y;
            if (bounds.Left + clampedX < parentBounds.Left)
            {
                clampedX = parentBounds.Left - bounds.Left;
            }
            else if (bounds.Right + clampedX > parentBounds.Right)
            {
                clampedX = parentBounds.Right - bounds.Right;
            }

            if (bounds.Top + clampedY < parentBounds.Top)
            {
                clampedY = parentBounds.Top - bounds.Top;
            }
            else if (bounds.Bottom + clampedY > parentBounds.Bottom)
            {
                clampedY = parentBounds.Bottom - bounds.Bottom;
            }

            return new UiPoint(clampedX, clampedY);
        }
    }
}
