using System;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Containers
{
    public class UiStackPanelNode : UiPanelNode
    {
        private UiHorizontalAlignment horizontalContentAlignment = UiHorizontalAlignment.Left;
        private UiOrientation orientation = UiOrientation.Horizontal;
        private UiThickness padding = UiThickness.Zero;
        private float spacing;
        private float totalMainSize;
        private UiVerticalAlignment verticalContentAlignment = UiVerticalAlignment.Top;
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
                InvalidateMeasure();
            }
        }

        public UiThickness Padding
        {
            get => this.padding;
            set
            {
                if (this.padding == value)
                {
                    return;
                }

                this.padding = value;
                InvalidateMeasure();
            }
        }

        public float Spacing
        {
            get => this.spacing;
            set
            {
                float newValue = Math.Max(0f, value);
                if (this.spacing == newValue)
                {
                    return;
                }

                this.spacing = newValue;
                InvalidateMeasure();
            }
        }

        public UiHorizontalAlignment HorizontalContentAlignment
        {
            get => this.horizontalContentAlignment;
            set
            {
                if (this.horizontalContentAlignment == value)
                {
                    return;
                }

                this.horizontalContentAlignment = value;
                InvalidateArrange();
            }
        }

        public UiVerticalAlignment VerticalContentAlignment
        {
            get => this.verticalContentAlignment;
            set
            {
                if (this.verticalContentAlignment == value)
                {
                    return;
                }

                this.verticalContentAlignment = value;
                InvalidateArrange();
            }
        }

        protected override void MeasureChildren(UiSize availableSize)
        {
            UiRect inner = GetInnerBounds(availableSize.Width, availableSize.Height);
            base.MeasureChildren(new UiSize(inner.Width, inner.Height));
        }

        protected override UiSize MeasureSelfAfterChildren(UiSize availableSize, UiSize measuredSize)
        {
            bool horizontal = Orientation == UiOrientation.Horizontal;
            float main = 0, cross = 0;
            int count = 0;
            foreach (var child in Tree)
            {
                if (!child.Visible) continue;
                var size = child.DesiredSize;
                main += horizontal ? size.Width : size.Height;
                cross = Math.Max(cross, horizontal ? size.Height : size.Width);
                count++;
            }
            totalMainSize = Math.Max(0, main + Spacing * Math.Max(0, count - 1));
            float width = Layout.Width ?? (horizontal ? totalMainSize : cross) + Padding.Horizontal;
            float height = Layout.Height ?? (horizontal ? cross : totalMainSize) + Padding.Vertical;
            return new(UiLayoutSpec.ClampSize(width, Layout.MinWidth, Layout.MaxWidth),
                UiLayoutSpec.ClampSize(height, Layout.MinHeight, Layout.MaxHeight));
        }

        protected override void ArrangeChildren()
        {
            UiRect innerBounds = GetInnerBounds(Bounds.Width, Bounds.Height);
            if (Orientation == UiOrientation.Vertical)
            {
                ArrangeVertical(innerBounds);
                return;
            }

            ArrangeHorizontal(innerBounds);
        }

        private UiRect GetInnerBounds(float width, float height) => new UiRect(0f, 0f, width, height).Deflate(Padding);

        private void ArrangeHorizontal(UiRect innerBounds)
        {
            float totalWidth = totalMainSize;
            float x = innerBounds.X + GetHorizontalOffset(HorizontalContentAlignment, innerBounds.Width, totalWidth);
            foreach (var child in Tree)
            {
                if (!child.Visible)
                {
                    continue;
                }

                UiSize childSize = child.DesiredSize;
                float height = VerticalContentAlignment == UiVerticalAlignment.Stretch ? innerBounds.Height : childSize.Height;
                float y = innerBounds.Y + GetVerticalOffset(VerticalContentAlignment, innerBounds.Height, height);
                child.Arrange(new UiRect(x, y, childSize.Width, Math.Max(0f, height)));
                x += childSize.Width + Spacing;
            }
        }

        private void ArrangeVertical(UiRect innerBounds)
        {
            float totalHeight = totalMainSize;
            float y = innerBounds.Y + GetVerticalOffset(VerticalContentAlignment, innerBounds.Height, totalHeight);
            foreach (var child in Tree)
            {
                if (!child.Visible)
                {
                    continue;
                }

                UiSize childSize = child.DesiredSize;
                float width = HorizontalContentAlignment == UiHorizontalAlignment.Stretch ? innerBounds.Width : childSize.Width;
                float x = innerBounds.X + GetHorizontalOffset(HorizontalContentAlignment, innerBounds.Width, width);
                child.Arrange(new UiRect(x, y, Math.Max(0f, width), childSize.Height));
                y += childSize.Height + Spacing;
            }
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
    }
}
