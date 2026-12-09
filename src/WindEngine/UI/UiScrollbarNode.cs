using System;

namespace WindEngine.UI
{
    public class UiScrollbarNode : HoverableUiNode
    {
        private Color borderColor = new(20, 26, 34, 255);
        private UiScrollViewNode boundScrollView;
        private float dragOffset;
        private Color focusColor = new(255, 236, 120, 255);
        private bool isDragging;
        private double largeStep;
        private double maximum = 100.0;
        private double minimum;
        private UiOrientation orientation = UiOrientation.Vertical;
        private double smallStep;
        private Color thumbColor = new(86, 124, 158, 240);
        private Image thumbImage;
        private Rect? thumbSourceRect;
        private Color trackColor = new(18, 24, 32, 190);
        private Image trackImage;
        private Rect? trackSourceRect;
        private double value;
        private double viewportExtent = 20.0;
        public UiScrollbarNode()
        {
            Focusable = true;
            HitTestMode = UiHitTestMode.Self;
        }

        internal override bool SuppressesAncestorDragScroll => true;

        public UiOrientation Orientation
        {
            get => this.orientation;
            set
            {
                if (this.orientation == value)
                {
                    return;
                }

                this.orientation = value;
                UpdateFromBoundScrollView();
                InvalidateMeasure();
            }
        }

        public double Minimum
        {
            get => this.minimum;
            set
            {
                if (this.minimum == value)
                {
                    return;
                }

                this.minimum = value;
                SetValue(this.value, false, false);
                InvalidateVisual();
            }
        }

        public double Maximum
        {
            get => this.maximum;
            set
            {
                if (this.maximum == value)
                {
                    return;
                }

                this.maximum = value;
                SetValue(this.value, false, false);
                InvalidateVisual();
            }
        }

        public double Value { get => this.value; set => SetValue(value, true, true); }

        public double ViewportExtent
        {
            get => this.viewportExtent;
            set
            {
                double newValue = Math.Max(0.0, value);
                if (this.viewportExtent == newValue)
                {
                    return;
                }

                this.viewportExtent = newValue;
                InvalidateVisual();
            }
        }

        public double SmallStep { get => this.smallStep; set => this.smallStep = Math.Max(0.0, value); }
        public double LargeStep { get => this.largeStep; set => this.largeStep = Math.Max(0.0, value); }

        public Color TrackColor
        {
            get => this.trackColor;
            set
            {
                this.trackColor = value;
                InvalidateVisual();
            }
        }

        public Color ThumbColor
        {
            get => this.thumbColor;
            set
            {
                this.thumbColor = value;
                InvalidateVisual();
            }
        }

        public Color BorderColor
        {
            get => this.borderColor;
            set
            {
                this.borderColor = value;
                InvalidateVisual();
            }
        }

        public Color FocusColor
        {
            get => this.focusColor;
            set
            {
                this.focusColor = value;
                InvalidateVisual();
            }
        }

        public Image TrackImage
        {
            get => this.trackImage;
            set
            {
                if (this.trackImage == value)
                {
                    return;
                }

                this.trackImage = value;
                InvalidateVisual();
            }
        }

        public Image ThumbImage
        {
            get => this.thumbImage;
            set
            {
                if (this.thumbImage == value)
                {
                    return;
                }

                this.thumbImage = value;
                InvalidateVisual();
            }
        }

        public Rect? TrackSourceRect
        {
            get => this.trackSourceRect;
            set
            {
                if (this.trackSourceRect == value)
                {
                    return;
                }

                this.trackSourceRect = value;
                InvalidateVisual();
            }
        }

        public Rect? ThumbSourceRect
        {
            get => this.thumbSourceRect;
            set
            {
                if (this.thumbSourceRect == value)
                {
                    return;
                }

                this.thumbSourceRect = value;
                InvalidateVisual();
            }
        }

        public UiScrollViewNode BoundScrollView
        {
            get => this.boundScrollView;
            set
            {
                if (this.boundScrollView == value)
                {
                    return;
                }

                if (this.boundScrollView != null)
                {
                    this.boundScrollView.ScrollChanged -= OnBoundScrollChanged;
                }

                this.boundScrollView = value;
                if (this.boundScrollView != null)
                {
                    this.boundScrollView.ScrollChanged += OnBoundScrollChanged;
                }

                UpdateFromBoundScrollView();
            }
        }

        public event Action<UiScrollbarNode, double> ValueChanged;
        public void SetRange(double minValue, double maxValue, double viewport)
        {
            this.minimum = minValue;
            this.maximum = maxValue;
            this.viewportExtent = Math.Max(0.0, viewport);
            SetValue(this.value, false, false);
            InvalidateVisual();
        }

        protected internal override bool OnPointerEvent(UiInputRouter inputRouter, UiPointerEvent e)
        {
            switch (e.Phase)
            {
                case UiPointerPhase.Down:
                    HandlePointerDown(e.Position);
                    return true;
                case UiPointerPhase.Move:
                    if (this.isDragging)
                    {
                        UpdateValueFromPointer(e.Position);
                    }

                    return true;
                case UiPointerPhase.Up:
                    if (this.isDragging)
                    {
                        UpdateValueFromPointer(e.Position);
                        this.isDragging = false;
                        InvalidateVisual();
                    }

                    return true;
                case UiPointerPhase.Cancel:
                    this.isDragging = false;
                    InvalidateVisual();
                    return true;
                case UiPointerPhase.Wheel:
                    int wheelDelta = Orientation == UiOrientation.Horizontal && e.HorizontalWheelDelta != 0 ? -e.HorizontalWheelDelta : e.WheelDelta;
                    if (wheelDelta == 0) return false;
                    if (BoundScrollView != null)
                    {
                        return BoundScrollView.ScrollWheel(wheelDelta, Orientation);
                    }

                    SetValue(Value - (wheelDelta / (float)InputMouseState.WheelDeltaPerStep * GetSmallStep()), true, true);
                    return true;
                default:
                    return true;
            }
        }

        protected internal override bool OnCommand(UiInputRouter inputRouter, UiCommand command)
        {
            switch (command)
            {
                case UiCommand.MoveLeft:
                case UiCommand.MoveUp:
                    SetValue(Value - GetSmallStep(), true, true);
                    return true;
                case UiCommand.MoveRight:
                case UiCommand.MoveDown:
                    SetValue(Value + GetSmallStep(), true, true);
                    return true;
                case UiCommand.PageUp:
                    SetValue(Value - GetLargeStep(), true, true);
                    return true;
                case UiCommand.PageDown:
                    SetValue(Value + GetLargeStep(), true, true);
                    return true;
                default:
                    return base.OnCommand(inputRouter, command);
            }
        }

        protected override UiSize MeasureSelf(UiSize availableSize)
        {
            UiSize naturalSize = Orientation == UiOrientation.Vertical ? new UiSize(18f, 160f) : new UiSize(160f, 18f);
            bool stretchX = Layout.AnchorMin.X != Layout.AnchorMax.X || Layout.HorizontalAlignment == UiHorizontalAlignment.Stretch;
            bool stretchY = Layout.AnchorMin.Y != Layout.AnchorMax.Y || Layout.VerticalAlignment == UiVerticalAlignment.Stretch;
            float width = Layout.Width ?? (stretchX ? availableSize.Width : naturalSize.Width);
            float height = Layout.Height ?? (stretchY ? availableSize.Height : naturalSize.Height);
            return new UiSize(ClampSize(width, Layout.MinWidth, Layout.MaxWidth), ClampSize(height, Layout.MinHeight, Layout.MaxHeight));
        }

        protected override void DrawSelf(Graphics g)
        {
            UiRect trackRect = LocalToAbsolute(GetTrackRect());
            if (TrackImage != null)
            {
                UiImageDrawing.DrawImage(g, TrackImage, TrackSourceRect, trackRect, Color.White);
            }
            else
            {
                g.SetColor(TrackColor);
                g.FillRect(trackRect.ToRect());
            }

            UiRect thumbRect = LocalToAbsolute(GetThumbRect());
            if (ThumbImage != null)
            {
                UiImageDrawing.DrawImage(g, ThumbImage, ThumbSourceRect, thumbRect, Color.White);
            }
            else
            {
                g.SetColor(ThumbColor);
                g.FillRect(thumbRect.ToRect());
                g.SetColor(IsFocusVisible || IsHovered || this.isDragging ? FocusColor : BorderColor);
                g.DrawRectInside(thumbRect.ToRect());
            }

            if (IsFocusVisible)
            {
                UiRect bounds = GetAbsoluteBounds();
                g.SetColor(FocusColor);
                g.DrawRectInside(bounds.ToRect());
            }
        }

        private void HandlePointerDown(UiPoint screenPoint)
        {
            UiPoint localPoint = AbsoluteToLocal(screenPoint);
            UiRect thumbRect = GetThumbRect();
            float axis = GetAxis(localPoint);
            if (thumbRect.Contains(localPoint))
            {
                this.isDragging = true;
                this.dragOffset = axis - GetAxisStart(thumbRect);
                InvalidateVisual();
                return;
            }

            double direction = axis < GetAxisStart(thumbRect) ? -1.0 : 1.0;
            SetValue(Value + (direction * GetLargeStep()), true, true);
        }

        private void UpdateValueFromPointer(UiPoint screenPoint)
        {
            UiPoint localPoint = AbsoluteToLocal(screenPoint);
            UiRect trackRect = GetTrackRect();
            UiRect thumbRect = GetThumbRect();
            float travelLength = Math.Max(0f, GetAxisLength(trackRect) - GetAxisLength(thumbRect));
            if (travelLength <= 0f)
            {
                SetValue(GetMinimum(), true, true);
                return;
            }

            float thumbStart = GetAxis(localPoint) - this.dragOffset;
            double normalizedValue = Clamp01((thumbStart - GetAxisStart(trackRect)) / travelLength);
            SetValue(GetMinimum() + (normalizedValue * GetRange()), true, true);
        }

        private void SetValue(double newValue, bool notify, bool updateBoundScrollView)
        {
            double nextValue = Math.Min(GetMaximum(), Math.Max(GetMinimum(), newValue));
            if (Math.Abs(this.value - nextValue) < 0.000001)
            {
                return;
            }

            this.value = nextValue;
            InvalidateVisual();
            if (updateBoundScrollView)
            {
                UpdateBoundScrollView();
            }

            if (notify)
            {
                ValueChanged?.Invoke(this, this.value);
            }
        }

        private void UpdateFromBoundScrollView()
        {
            if (BoundScrollView == null)
            {
                return;
            }

            if (Orientation == UiOrientation.Vertical)
            {
                this.minimum = 0.0;
                this.maximum = Math.Max(0.0, BoundScrollView.ContentSize.Height - BoundScrollView.ViewportSize.Height);
                this.viewportExtent = BoundScrollView.ViewportSize.Height;
                SetValue(BoundScrollView.ScrollY, false, false);
            }
            else
            {
                this.minimum = 0.0;
                this.maximum = Math.Max(0.0, BoundScrollView.ContentSize.Width - BoundScrollView.ViewportSize.Width);
                this.viewportExtent = BoundScrollView.ViewportSize.Width;
                SetValue(BoundScrollView.ScrollX, false, false);
            }

            InvalidateVisual();
        }

        private void UpdateBoundScrollView()
        {
            if (BoundScrollView == null)
            {
                return;
            }

            if (Orientation == UiOrientation.Vertical)
            {
                BoundScrollView.SetScrollOffset(BoundScrollView.ScrollX, (float)Value);
                return;
            }

            BoundScrollView.SetScrollOffset((float)Value, BoundScrollView.ScrollY);
        }

        private void OnBoundScrollChanged(UiScrollViewNode scrollView)
        {
            UpdateFromBoundScrollView();
        }

        private UiRect GetTrackRect()
        {
            return new UiRect(0f, 0f, Bounds.Width, Bounds.Height);
        }

        private UiRect GetThumbRect()
        {
            UiRect trackRect = GetTrackRect();
            double range = GetRange();
            float trackLength = GetAxisLength(trackRect);
            if (range <= 0.0 || trackLength <= 0f)
            {
                return trackRect;
            }

            float thumbLength = (float)(trackLength * (ViewportExtent / (ViewportExtent + range)));
            thumbLength = Clamp(thumbLength, Math.Min(18f, trackLength), trackLength);
            float travelLength = Math.Max(0f, trackLength - thumbLength);
            float thumbStart = GetAxisStart(trackRect) + ((float)GetNormalizedValue() * travelLength);
            if (Orientation == UiOrientation.Vertical)
            {
                return new UiRect(trackRect.X, thumbStart, trackRect.Width, thumbLength);
            }

            return new UiRect(thumbStart, trackRect.Y, thumbLength, trackRect.Height);
        }

        private double GetSmallStep()
        {
            if (SmallStep > 0.0)
            {
                return SmallStep;
            }

            return Math.Max(1.0, ViewportExtent * 0.1);
        }

        private double GetLargeStep()
        {
            if (LargeStep > 0.0)
            {
                return LargeStep;
            }

            return Math.Max(1.0, ViewportExtent * 0.9);
        }

        private double GetNormalizedValue()
        {
            double range = GetRange();
            return range <= 0.0 ? 0.0 : Clamp01((Value - GetMinimum()) / range);
        }

        private double GetRange()
        {
            return Math.Max(0.0, GetMaximum() - GetMinimum());
        }

        private double GetMinimum()
        {
            return Math.Min(Minimum, Maximum);
        }

        private double GetMaximum()
        {
            return Math.Max(Minimum, Maximum);
        }

        private float GetAxis(UiPoint point)
        {
            return Orientation == UiOrientation.Vertical ? point.Y : point.X;
        }

        private float GetAxisStart(UiRect rect)
        {
            return Orientation == UiOrientation.Vertical ? rect.Y : rect.X;
        }

        private float GetAxisLength(UiRect rect)
        {
            return Orientation == UiOrientation.Vertical ? rect.Height : rect.Width;
        }

        private static double Clamp01(double value)
        {
            return Math.Min(1.0, Math.Max(0.0, value));
        }

        private static float Clamp(float value, float minimum, float maximum)
        {
            return Math.Min(maximum, Math.Max(minimum, value));
        }

        private static float ClampSize(float size, float? minimum, float? maximum)
        {
            float result = Math.Max(0f, size);
            if (minimum.HasValue)
            {
                result = Math.Max(result, minimum.Value);
            }

            if (maximum.HasValue)
            {
                result = Math.Min(result, maximum.Value);
            }

            return Math.Max(0f, result);
        }
    }
}
