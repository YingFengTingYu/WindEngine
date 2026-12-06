using System;

namespace WindEngine.UI
{
    public class UiStackPanelNode : UiPanelNode
    {
        private UiHorizontalAlignment horizontalContentAlignment = UiHorizontalAlignment.Left;
        private UiOrientation orientation = UiOrientation.Horizontal;
        private UiThickness padding = UiThickness.Zero;
        private float spacing;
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

        protected override UiSize MeasureSelf(UiSize availableSize) => Layout.ResolveMeasureSize(availableSize);

        protected override void MeasureChildren(UiSize availableSize)
        {
            UiRect inner = GetInnerBounds(availableSize.Width, availableSize.Height);
            base.MeasureChildren(new UiSize(inner.Width, inner.Height));
        }

        protected override UiSize MeasureSelfAfterChildren(UiSize availableSize, UiSize measuredSize)
        {
            UiSize contentSize = Orientation == UiOrientation.Horizontal ? MeasureHorizontalContent() : MeasureVerticalContent();
            float width = Layout.Width ?? contentSize.Width;
            float height = Layout.Height ?? contentSize.Height;
            return new UiSize(ClampSize(width, Layout.MinWidth, Layout.MaxWidth), ClampSize(height, Layout.MinHeight, Layout.MaxHeight));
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
            float totalWidth = GetTotalMainSize(true);
            float x = innerBounds.X + GetHorizontalOffset(HorizontalContentAlignment, innerBounds.Width, totalWidth);
            foreach (UiNode child in Children)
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
            float totalHeight = GetTotalMainSize(false);
            float y = innerBounds.Y + GetVerticalOffset(VerticalContentAlignment, innerBounds.Height, totalHeight);
            foreach (UiNode child in Children)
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

        private UiSize MeasureHorizontalContent()
        {
            float width = GetTotalMainSize(true) + Padding.Horizontal;
            float height = GetMaxCrossSize(true) + Padding.Vertical;
            return new UiSize(width, height);
        }

        private UiSize MeasureVerticalContent()
        {
            float width = GetMaxCrossSize(false) + Padding.Horizontal;
            float height = GetTotalMainSize(false) + Padding.Vertical;
            return new UiSize(width, height);
        }

        private float GetTotalMainSize(bool horizontal)
        {
            float totalSize = 0f;
            int visibleChildCount = 0;
            foreach (UiNode child in Children)
            {
                if (!child.Visible)
                {
                    continue;
                }

                visibleChildCount++;
                totalSize += horizontal ? child.DesiredSize.Width : child.DesiredSize.Height;
            }

            if (visibleChildCount > 1)
            {
                totalSize += Spacing * (visibleChildCount - 1);
            }

            return Math.Max(0f, totalSize);
        }

        private float GetMaxCrossSize(bool horizontal)
        {
            float maxSize = 0f;
            foreach (UiNode child in Children)
            {
                if (!child.Visible)
                {
                    continue;
                }

                maxSize = Math.Max(maxSize, horizontal ? child.DesiredSize.Height : child.DesiredSize.Width);
            }

            return Math.Max(0f, maxSize);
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
