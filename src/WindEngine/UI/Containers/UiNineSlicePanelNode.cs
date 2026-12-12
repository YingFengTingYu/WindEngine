using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using System;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Styling;

namespace WindEngine.UI.Containers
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
            => Layout.MeasureControl(availableSize, GetNaturalSize());

        protected override void ArrangeChildren()
        {
            UiRect innerBounds = new UiRect(0f, 0f, Bounds.Width, Bounds.Height).Deflate(ContentPadding);
            foreach (UiNode child in Children)
            {
                UiRect childBounds = child.Layout.Arrange(innerBounds, child.DesiredSize);
                child.Arrange(childBounds);
            }
        }

        protected override void DrawSelf(DrawingContext g)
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
    }
}
