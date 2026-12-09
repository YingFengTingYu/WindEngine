using System;

namespace WindEngine.UI
{
    public class UiSliderNode : HoverableUiNode
    {
        private Color borderColor = new(24, 30, 38, 255);
        private Color fillColor = new(238, 214, 96, 255);
        private Color focusColor = new(255, 236, 120, 255);
        private bool isDragging;
        private double largeStep = 0.1;
        private double maximum = 1.0;
        private double minimum;
        private UiOrientation orientation = UiOrientation.Horizontal;
        private double step;
        private Color thumbColor = new(92, 132, 168, 255);
        private Image thumbImage;
        private Rect? thumbImageSourceRect;
        private float thumbSize = 24f;
        private UiSize? thumbVisualSize;
        private Color trackColor = new(22, 30, 40, 210);
        private Image trackImage;
        private Image trackMaxImage;
        private Image trackMinImage;
        private Rect? trackSourceRect;
        private float trackThickness = 8f;
        private bool drawFocusRect = true;
        private double value;
        public UiSliderNode()
        {
            Focusable = true;
            HitTestMode = UiHitTestMode.Self;
        }

        public override AccessibilityInfo GetAccessibilityInfo()
        {
            return AccessibilityInfoProvider?.Invoke() ?? new AccessibilityInfo(AccessibleName, AccessibilityRole.Slider,
                Value.ToString("0.##", Services?.Localization.NumberFormat), AccessibleDescription);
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
                SetValue(this.value, false);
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
                SetValue(this.value, false);
                InvalidateVisual();
            }
        }

        public double Value { get => this.value; set => SetValue(value); }
        public double Step { get => this.step; set => this.step = Math.Max(0.0, value); }
        public double LargeStep { get => this.largeStep; set => this.largeStep = Math.Max(0.0, value); }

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
                InvalidateVisual();
            }
        }

        public float TrackThickness
        {
            get => this.trackThickness;
            set
            {
                float newValue = Math.Max(1f, value);
                if (this.trackThickness == newValue)
                {
                    return;
                }

                this.trackThickness = newValue;
                InvalidateVisual();
            }
        }

        public float ThumbSize
        {
            get => this.thumbSize;
            set
            {
                float newValue = Math.Max(1f, value);
                if (this.thumbSize == newValue)
                {
                    return;
                }

                this.thumbSize = newValue;
                InvalidateMeasure();
            }
        }

        public UiSize? ThumbVisualSize
        {
            get => this.thumbVisualSize;
            set
            {
                if (this.thumbVisualSize == value)
                {
                    return;
                }

                this.thumbVisualSize = value;
                InvalidateMeasure();
            }
        }

        public Color TrackColor
        {
            get => this.trackColor;
            set
            {
                this.trackColor = value;
                InvalidateVisual();
            }
        }

        public Color FillColor
        {
            get => this.fillColor;
            set
            {
                this.fillColor = value;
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

        public Image TrackMinImage
        {
            get => this.trackMinImage;
            set
            {
                if (this.trackMinImage == value)
                {
                    return;
                }

                this.trackMinImage = value;
                InvalidateVisual();
            }
        }

        public Image TrackMaxImage
        {
            get => this.trackMaxImage;
            set
            {
                if (this.trackMaxImage == value)
                {
                    return;
                }

                this.trackMaxImage = value;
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
                InvalidateMeasure();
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

        public Rect? ThumbImageSourceRect
        {
            get => this.thumbImageSourceRect;
            set
            {
                if (this.thumbImageSourceRect == value)
                {
                    return;
                }

                this.thumbImageSourceRect = value;
                InvalidateMeasure();
            }
        }

        public bool DrawFocusRect
        {
            get => this.drawFocusRect;
            set
            {
                if (this.drawFocusRect == value)
                {
                    return;
                }

                this.drawFocusRect = value;
                InvalidateVisual();
            }
        }

        public Action<UiSliderNode, double> ValueChanged { get; set; }
        public bool IsDragging => this.isDragging;

        public void SetValue(double newValue)
        {
            SetValue(newValue, true);
        }

        public void SetValue(double newValue, bool notify)
        {
            double normalizedValue = NormalizeValue(newValue);
            if (Math.Abs(this.value - normalizedValue) < 0.000001)
            {
                return;
            }

            this.value = normalizedValue;
            NotifyAccessibilityChanged();
            InvalidateVisual();
            if (notify)
            {
                ValueChanged?.Invoke(this, this.value);
            }
        }

        protected internal override bool OnPointerEvent(UiInputRouter inputRouter, UiPointerEvent e)
        {
            switch (e.Phase)
            {
                case UiPointerPhase.Down:
                    this.isDragging = true;
                    UpdateValueFromPoint(e.Position);
                    return true;
                case UiPointerPhase.Move:
                    if (this.isDragging)
                    {
                        UpdateValueFromPoint(e.Position);
                    }

                    return true;
                case UiPointerPhase.Up:
                    if (this.isDragging)
                    {
                        UpdateValueFromPoint(e.Position);
                        this.isDragging = false;
                    }

                    return true;
                case UiPointerPhase.Cancel:
                    this.isDragging = false;
                    InvalidateVisual();
                    return true;
                case UiPointerPhase.Wheel:
                    if (e.WheelDelta == 0) return false;
                    SetValue(Value + (e.WheelSteps * GetSmallStep()));
                    return true;
                default:
                    return true;
            }
        }

        protected internal override bool OnCommand(UiInputRouter inputRouter, UiCommand command)
        {
            switch (command)
            {
                case UiCommand.MoveLeft when Orientation == UiOrientation.Horizontal:
                case UiCommand.MoveDown when Orientation == UiOrientation.Vertical:
                    SetValue(Value - GetSmallStep());
                    return true;
                case UiCommand.MoveRight when Orientation == UiOrientation.Horizontal:
                case UiCommand.MoveUp when Orientation == UiOrientation.Vertical:
                    SetValue(Value + GetSmallStep());
                    return true;
                case UiCommand.PageDown:
                    SetValue(Value - GetLargeStep());
                    return true;
                case UiCommand.PageUp:
                    SetValue(Value + GetLargeStep());
                    return true;
                default:
                    return base.OnCommand(inputRouter, command);
            }
        }

        protected override UiSize MeasureSelf(UiSize availableSize)
        {
            UiSize naturalSize = GetNaturalSize();
            bool stretchX = Layout.AnchorMin.X != Layout.AnchorMax.X || Layout.HorizontalAlignment == UiHorizontalAlignment.Stretch;
            bool stretchY = Layout.AnchorMin.Y != Layout.AnchorMax.Y || Layout.VerticalAlignment == UiVerticalAlignment.Stretch;
            float width = Layout.Width ?? (stretchX ? availableSize.Width : naturalSize.Width);
            float height = Layout.Height ?? (stretchY ? availableSize.Height : naturalSize.Height);
            return new UiSize(ClampSize(width, Layout.MinWidth, Layout.MaxWidth), ClampSize(height, Layout.MinHeight, Layout.MaxHeight));
        }

        protected override void DrawSelf(Graphics g)
        {
            UiRect trackRect = GetTrackRect();
            UiRect thumbRect = GetThumbRect(trackRect);
            DrawTrack(g, trackRect, thumbRect);
            DrawThumb(g, thumbRect);
            if (DrawFocusRect && IsFocusVisible)
            {
                UiRect bounds = GetAbsoluteBounds();
                g.SetColor(FocusColor);
                g.DrawRectInside(bounds.ToRect());
            }
        }

        protected virtual void UpdateValueFromPoint(UiPoint screenPoint)
        {
            UiPoint localPoint = AbsoluteToLocal(screenPoint);
            UiRect trackRect = GetTrackRect();
            double normalizedValue;
            if (Orientation == UiOrientation.Vertical)
            {
                normalizedValue = trackRect.Height <= 0f ? 0.0 : (trackRect.Bottom - localPoint.Y) / trackRect.Height;
            }
            else
            {
                normalizedValue = trackRect.Width <= 0f ? 0.0 : (localPoint.X - trackRect.Left) / trackRect.Width;
            }

            SetValue(GetMinimum() + (Clamp01(normalizedValue) * GetRange()));
        }

        private void DrawTrack(Graphics g, UiRect localTrackRect, UiRect localThumbRect)
        {
            if (TrackMinImage != null && TrackMaxImage != null)
            {
                UiRect localFillRect = GetFillRect(localTrackRect, localThumbRect);
                UiRect localMaxRect = GetRemainingTrackRect(localTrackRect, localFillRect);
                UiImageDrawing.DrawImage(g, TrackMinImage, TrackSourceRect, LocalToAbsolute(localFillRect), Color.White);
                UiImageDrawing.DrawImage(g, TrackMaxImage, TrackSourceRect, LocalToAbsolute(localMaxRect), Color.White);
                return;
            }

            UiRect trackRect = LocalToAbsolute(localTrackRect);
            if (TrackImage != null)
            {
                UiImageDrawing.DrawImage(g, TrackImage, TrackSourceRect, trackRect, Color.White);
                return;
            }

            g.SetColor(TrackColor);
            g.FillRect(trackRect.ToRect());
            g.SetColor(FillColor);
            g.FillRect(LocalToAbsolute(GetFillRect(localTrackRect, localThumbRect)).ToRect());
        }

        protected virtual void DrawThumb(Graphics g, UiRect localThumbRect)
        {
            UiRect thumbRect = LocalToAbsolute(localThumbRect);
            if (ThumbImage != null)
            {
                UiImageDrawing.DrawImage(g, ThumbImage, ThumbImageSourceRect, thumbRect, Color.White);
                return;
            }

            g.SetColor(ThumbColor);
            g.FillRect(thumbRect.ToRect());
            g.SetColor(IsFocusVisible || IsHovered || this.isDragging ? FocusColor : BorderColor);
            g.DrawRectInside(thumbRect.ToRect());
        }

        protected UiRect GetTrackRect()
        {
            UiSize visualThumbSize = GetThumbVisualSize();
            if (Orientation == UiOrientation.Vertical)
            {
                float width = Math.Min(TrackThickness, Bounds.Width);
                return new UiRect((Bounds.Width - width) * 0.5f, visualThumbSize.Height * 0.5f, width, Math.Max(0f, Bounds.Height - visualThumbSize.Height));
            }

            float height = Math.Min(TrackThickness, Bounds.Height);
            return new UiRect(visualThumbSize.Width * 0.5f, (Bounds.Height - height) * 0.5f, Math.Max(0f, Bounds.Width - visualThumbSize.Width), height);
        }

        private UiRect GetThumbRect(UiRect trackRect)
        {
            UiSize visualThumbSize = GetThumbVisualSize();
            double normalizedValue = GetNormalizedValue();
            if (Orientation == UiOrientation.Vertical)
            {
                float centerY = trackRect.Bottom - (float)(normalizedValue * trackRect.Height);
                return new UiRect((Bounds.Width - visualThumbSize.Width) * 0.5f, centerY - (visualThumbSize.Height * 0.5f), visualThumbSize.Width, visualThumbSize.Height);
            }

            float centerX = trackRect.Left + (float)(normalizedValue * trackRect.Width);
            return new UiRect(centerX - (visualThumbSize.Width * 0.5f), (Bounds.Height - visualThumbSize.Height) * 0.5f, visualThumbSize.Width, visualThumbSize.Height);
        }

        private UiRect GetFillRect(UiRect trackRect, UiRect thumbRect)
        {
            if (Orientation == UiOrientation.Vertical)
            {
                float centerY = thumbRect.Center.Y;
                return new UiRect(trackRect.X, centerY, trackRect.Width, Math.Max(0f, trackRect.Bottom - centerY));
            }

            float centerX = thumbRect.Center.X;
            return new UiRect(trackRect.X, trackRect.Y, Math.Max(0f, centerX - trackRect.X), trackRect.Height);
        }

        private UiRect GetRemainingTrackRect(UiRect trackRect, UiRect fillRect)
        {
            if (Orientation == UiOrientation.Vertical)
            {
                return new UiRect(trackRect.X, trackRect.Y, trackRect.Width, Math.Max(0f, fillRect.Y - trackRect.Y));
            }

            return new UiRect(fillRect.Right, trackRect.Y, Math.Max(0f, trackRect.Right - fillRect.Right), trackRect.Height);
        }

        private double NormalizeValue(double newValue)
        {
            double minValue = GetMinimum();
            double maxValue = GetMaximum();
            double clampedValue = Math.Min(maxValue, Math.Max(minValue, newValue));
            if (Step <= 0.0)
            {
                return clampedValue;
            }

            double steppedValue = minValue + (Math.Round((clampedValue - minValue) / Step) * Step);
            return Math.Min(maxValue, Math.Max(minValue, steppedValue));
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

        private double GetSmallStep()
        {
            if (Step > 0.0)
            {
                return Step;
            }

            double range = GetRange();
            return range <= 0.0 ? 0.0 : range * 0.05;
        }

        private double GetLargeStep()
        {
            if (LargeStep > 0.0)
            {
                return LargeStep;
            }

            double range = GetRange();
            return range <= 0.0 ? 0.0 : range * 0.2;
        }

        private UiSize GetThumbVisualSize()
        {
            if (ThumbVisualSize.HasValue)
            {
                UiSize size = ThumbVisualSize.Value;
                return new UiSize(Math.Max(1f, size.Width), Math.Max(1f, size.Height));
            }

            if (ThumbImage == null)
            {
                return new UiSize(ThumbSize, ThumbSize);
            }

            Rect sourceRect = ThumbImageSourceRect ?? new Rect(0, 0, ThumbImage.Width, ThumbImage.Height);
            return new UiSize(Math.Max(1f, sourceRect.Width), Math.Max(1f, sourceRect.Height));
        }

        private UiSize GetNaturalSize()
        {
            UiSize visualThumbSize = GetThumbVisualSize();
            if (Orientation == UiOrientation.Vertical)
            {
                return new UiSize(Math.Max(visualThumbSize.Width, TrackThickness), 140f);
            }

            return new UiSize(180f, Math.Max(visualThumbSize.Height, TrackThickness));
        }

        private static double Clamp01(double value)
        {
            return Math.Min(1.0, Math.Max(0.0, value));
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
