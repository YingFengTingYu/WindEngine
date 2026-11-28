using System;

namespace WindEngine.UI
{
    public class UiImageNode : UiNode
    {
        private bool clickable;
        private UiHorizontalAlignment horizontalImageAlignment = UiHorizontalAlignment.Center;
        private Image image;
        private int pressedPointerId = int.MinValue;
        private Rect? sourceRect;
        private UiImageStretch stretch = UiImageStretch.Uniform;
        private Color tintColor = Color.White;
        private bool useMatrixDrawing;
        private UiVerticalAlignment verticalImageAlignment = UiVerticalAlignment.Center;
        public UiImageNode()
        {
            HitTestMode = UiHitTestMode.None;
        }

        public bool Clickable
        {
            get => this.clickable;
            set
            {
                if (this.clickable == value)
                {
                    return;
                }

                this.clickable = value;
                Focusable = value;
                HitTestMode = value ? UiHitTestMode.Self : UiHitTestMode.None;
                if (!value)
                {
                    this.pressedPointerId = int.MinValue;
                }
            }
        }

        public Image Image
        {
            get => this.image;
            set
            {
                if (this.image == value)
                {
                    return;
                }

                this.image = value;
                InvalidateMeasure();
            }
        }

        public Rect? SourceRect
        {
            get => this.sourceRect;
            set
            {
                if (this.sourceRect == value)
                {
                    return;
                }

                this.sourceRect = value;
                InvalidateMeasure();
            }
        }

        public UiImageStretch Stretch
        {
            get => this.stretch;
            set
            {
                if (this.stretch == value)
                {
                    return;
                }

                this.stretch = value;
                InvalidateVisual();
            }
        }

        public UiHorizontalAlignment HorizontalImageAlignment
        {
            get => this.horizontalImageAlignment;
            set
            {
                if (this.horizontalImageAlignment == value)
                {
                    return;
                }

                this.horizontalImageAlignment = value;
                InvalidateVisual();
            }
        }

        public UiVerticalAlignment VerticalImageAlignment
        {
            get => this.verticalImageAlignment;
            set
            {
                if (this.verticalImageAlignment == value)
                {
                    return;
                }

                this.verticalImageAlignment = value;
                InvalidateVisual();
            }
        }

        public Color TintColor
        {
            get => this.tintColor;
            set
            {
                if (this.tintColor == value)
                {
                    return;
                }

                this.tintColor = value;
                InvalidateVisual();
            }
        }

        public bool UseMatrixDrawing
        {
            get => this.useMatrixDrawing;
            set
            {
                if (this.useMatrixDrawing == value)
                {
                    return;
                }

                this.useMatrixDrawing = value;
                InvalidateVisual();
            }
        }

        protected override void OnHoverChanged(bool hovered)
        {
            base.OnHoverChanged(hovered);
            if (this.clickable)
            {
                Services?.Cursor.SwitchIfHovered(MouseCursorType.Link, hovered);
            }
        }

        public override void OnUnreachable()
        {
            base.OnUnreachable();
            if (this.clickable)
            {
                SetHovered(false);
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

        protected internal override bool OnPointerEvent(UiInputRouter inputRouter, UiPointerEvent e)
        {
            if (!Clickable)
            {
                return false;
            }

            switch (e.Phase)
            {
                case UiPointerPhase.Down:
                    this.pressedPointerId = e.PointerId;
                    Press(inputRouter);
                    return true;
                case UiPointerPhase.Up:
                    bool shouldActivate = this.pressedPointerId == e.PointerId && GetAbsoluteBounds().Contains(e.Position);
                    this.pressedPointerId = int.MinValue;
                    if (shouldActivate)
                    {
                        Activate(inputRouter);
                    }

                    return true;
                case UiPointerPhase.Cancel:
                    if (this.pressedPointerId == e.PointerId)
                    {
                        this.pressedPointerId = int.MinValue;
                    }

                    return true;
                default:
                    return true;
            }
        }

        protected override void DrawSelf(Graphics g)
        {
            if (Image == null)
            {
                return;
            }

            Rect source = SourceRect ?? new Rect(0, 0, Image.Width, Image.Height);
            if (source.Width <= 0 || source.Height <= 0)
            {
                return;
            }

            UiRect localDestination = ResolveDestination(source);
            UiRect screenDestination = GetAbsoluteTransform().TransformRect(localDestination);
            if (UseMatrixDrawing)
            {
                UiImageDrawing.DrawImageMatrix(g, Image, source, screenDestination, TintColor);
            }
            else
            {
                UiImageDrawing.DrawImage(g, Image, source, screenDestination, TintColor);
            }
        }

        private UiRect ResolveDestination(Rect source)
        {
            if (Stretch == UiImageStretch.Fill)
            {
                return new UiRect(0f, 0f, Bounds.Width, Bounds.Height);
            }

            float width = source.Width;
            float height = source.Height;
            if (Stretch == UiImageStretch.Uniform || Stretch == UiImageStretch.UniformToFill)
            {
                if (source.Width <= 0 || source.Height <= 0 || Bounds.Width <= 0f || Bounds.Height <= 0f)
                {
                    return UiRect.Empty;
                }

                float scaleX = Bounds.Width / source.Width;
                float scaleY = Bounds.Height / source.Height;
                float scale = Stretch == UiImageStretch.UniformToFill ? Math.Max(scaleX, scaleY) : Math.Min(scaleX, scaleY);
                width = source.Width * scale;
                height = source.Height * scale;
            }

            float x = GetHorizontalOffset(HorizontalImageAlignment, Bounds.Width, width);
            float y = GetVerticalOffset(VerticalImageAlignment, Bounds.Height, height);
            return new UiRect(x, y, Math.Max(0f, width), Math.Max(0f, height));
        }

        private UiSize GetNaturalSize()
        {
            if (Image == null)
            {
                return UiSize.Zero;
            }

            Rect source = SourceRect ?? new Rect(0, 0, Image.Width, Image.Height);
            return new UiSize(Math.Max(0, source.Width), Math.Max(0, source.Height));
        }

        private static float GetHorizontalOffset(UiHorizontalAlignment alignment, float availableWidth, float width)
        {
            return alignment switch
            {
                UiHorizontalAlignment.Center => (availableWidth - width) * 0.5f,
                UiHorizontalAlignment.Right => availableWidth - width,
                _ => 0f
            };
        }

        private static float GetVerticalOffset(UiVerticalAlignment alignment, float availableHeight, float height)
        {
            return alignment switch
            {
                UiVerticalAlignment.Center => (availableHeight - height) * 0.5f,
                UiVerticalAlignment.Bottom => availableHeight - height,
                _ => 0f
            };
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
