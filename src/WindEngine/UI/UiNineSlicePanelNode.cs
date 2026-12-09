using System;

namespace WindEngine.UI
{
    public class UiNineSlicePanelNode : UiPanelNode
    {
        private UiThickness contentPadding = UiThickness.Zero;
        private bool drawImageCenter = true;
        private Image image;
        private UiThickness imageSlice = UiThickness.Zero;
        private Rect? sourceRect;
        private Color tintColor = Color.White;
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

        public UiThickness ImageSlice
        {
            get => this.imageSlice;
            set
            {
                if (this.imageSlice == value)
                {
                    return;
                }

                this.imageSlice = value;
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

        public bool DrawImageCenter
        {
            get => this.drawImageCenter;
            set
            {
                if (this.drawImageCenter == value)
                {
                    return;
                }

                this.drawImageCenter = value;
                InvalidateVisual();
            }
        }

        public UiThickness ContentPadding
        {
            get => this.contentPadding;
            set
            {
                if (this.contentPadding == value)
                {
                    return;
                }

                this.contentPadding = value;
                InvalidateArrange();
            }
        }

        public override void ApplyStyle(UiStyle style)
        {
            if (style == null)
            {
                throw new ArgumentNullException(nameof(style));
            }

            FillColor = style.FillColor;
            BorderColor = style.BorderColor;
            DrawBorder = style.BorderColor.Alpha > 0;
            Image = style.Image;
            SourceRect = style.ImageSourceRect;
            ImageSlice = style.ImageSlice;
            TintColor = style.ImageTintColor;
            DrawImageCenter = style.DrawImageCenter;
            ContentPadding = style.Padding;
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

        protected override void ArrangeChildren()
        {
            UiRect innerBounds = new UiRect(0f, 0f, Bounds.Width, Bounds.Height).Deflate(ContentPadding);
            foreach (UiNode child in Children)
            {
                UiRect childBounds = child.Layout.Arrange(innerBounds, child.DesiredSize);
                child.Arrange(childBounds);
            }
        }

        protected override void DrawSelf(Graphics g)
        {
            UiRect bounds = GetAbsoluteBounds();
            if (FillColor.Alpha > 0)
            {
                g.SetColor(FillColor);
                g.FillRect(bounds.ToRect());
            }

            UiImageDrawing.DrawNineSlice(g, Image, SourceRect, bounds, ImageSlice, DrawImageCenter, TintColor);
            if (DrawBorder && BorderColor.Alpha > 0)
            {
                g.SetColor(BorderColor);
                g.DrawRectInside(bounds.ToRect());
            }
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
