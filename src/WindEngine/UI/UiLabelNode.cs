using System;
using System.Collections.Generic;

namespace WindEngine.UI
{
    public class UiLabelNode : UiNode
    {
        private Font font;
        private UiHorizontalAlignment horizontalAlignment = UiHorizontalAlignment.Left;
        private float lineSpacing = 2f;
        private int maxLines = int.MaxValue;
        private UiThickness padding = UiThickness.Zero;
        private Color shadowColor = Color.Transparent;
        private UiPoint shadowOffset = UiPoint.Zero;
        private string text = string.Empty;
        private Color textColor = Color.White;
        private UiVerticalAlignment verticalAlignment = UiVerticalAlignment.Center;
        private UiTextWrapping wrapping = UiTextWrapping.NoWrap;
        public UiLabelNode()
        {
            HitTestMode = UiHitTestMode.None;
        }

        public string Text
        {
            get => this.text;
            set
            {
                string newValue = value ?? string.Empty;
                if (this.text == newValue)
                {
                    return;
                }

                this.text = newValue;
                InvalidateMeasure();
            }
        }

        public Font Font
        {
            get => this.font;
            set
            {
                if (this.font == value)
                {
                    return;
                }

                this.font = value;
                InvalidateMeasure();
            }
        }

        public Color TextColor
        {
            get => this.textColor;
            set
            {
                if (this.textColor == value)
                {
                    return;
                }

                this.textColor = value;
                InvalidateVisual();
            }
        }

        public Color ShadowColor
        {
            get => this.shadowColor;
            set
            {
                if (this.shadowColor == value)
                {
                    return;
                }

                this.shadowColor = value;
                InvalidateVisual();
            }
        }

        public UiPoint ShadowOffset
        {
            get => this.shadowOffset;
            set
            {
                if (this.shadowOffset == value)
                {
                    return;
                }

                this.shadowOffset = value;
                InvalidateVisual();
            }
        }

        public UiHorizontalAlignment HorizontalAlignment
        {
            get => this.horizontalAlignment;
            set
            {
                if (this.horizontalAlignment == value)
                {
                    return;
                }

                this.horizontalAlignment = value;
                InvalidateVisual();
            }
        }

        public UiVerticalAlignment VerticalAlignment
        {
            get => this.verticalAlignment;
            set
            {
                if (this.verticalAlignment == value)
                {
                    return;
                }

                this.verticalAlignment = value;
                InvalidateVisual();
            }
        }

        private TextTrimming trimming;
        public TextTrimming Trimming
        {
            get => trimming;
            set { if (trimming != value) { trimming = value; InvalidateMeasure(); } }
        }

        public UiTextWrapping Wrapping
        {
            get => this.wrapping;
            set
            {
                if (this.wrapping == value)
                {
                    return;
                }

                this.wrapping = value;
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

        public float LineSpacing
        {
            get => this.lineSpacing;
            set
            {
                float newValue = Math.Max(0f, value);
                if (this.lineSpacing == newValue)
                {
                    return;
                }

                this.lineSpacing = newValue;
                InvalidateMeasure();
            }
        }

        public int MaxLines
        {
            get => this.maxLines;
            set
            {
                int newValue = Math.Max(1, value);
                if (this.maxLines == newValue)
                {
                    return;
                }

                this.maxLines = newValue;
                InvalidateMeasure();
            }
        }

        public void ApplyStyle(UiStyle style)
        {
            if (style == null)
            {
                throw new ArgumentNullException(nameof(style));
            }

            Font = style.Font ?? Font;
            TextColor = style.TextColor;
            if (style.Padding != UiThickness.Zero)
            {
                Padding = style.Padding;
            }
        }

        protected override UiSize MeasureSelf(UiSize availableSize)
        {
            UiSize naturalSize = MeasureText(ResolveTextWidth(availableSize));
            bool stretchX = Layout.AnchorMin.X != Layout.AnchorMax.X || Layout.HorizontalAlignment == UiHorizontalAlignment.Stretch;
            bool stretchY = Layout.AnchorMin.Y != Layout.AnchorMax.Y || Layout.VerticalAlignment == UiVerticalAlignment.Stretch;
            float width = Layout.Width ?? (stretchX ? availableSize.Width : naturalSize.Width);
            float height = Layout.Height ?? (stretchY ? availableSize.Height : naturalSize.Height);
            return new UiSize(ClampSize(width, Layout.MinWidth, Layout.MaxWidth), ClampSize(height, Layout.MinHeight, Layout.MaxHeight));
        }

        protected override void DrawSelf(Graphics g)
        {
            if (Font == null || string.IsNullOrEmpty(Text))
            {
                return;
            }

            var layout = BuildLayout(Math.Max(0f, Bounds.Width - Padding.Horizontal));
            float y = Padding.Top + GetVerticalOffset(Bounds.Height - Padding.Vertical, layout.Height);
            foreach (var line in layout.Lines)
            {
                foreach (var fragment in line.Fragments)
                {
                    UiPoint baseline = new(Padding.Left + fragment.X, y + line.Baseline);
                    if (ShadowColor.Alpha > 0)
                        DrawText(g, Font, fragment.Text, ShadowColor, new(baseline.X + ShadowOffset.X, baseline.Y + ShadowOffset.Y));
                    DrawText(g, Font, fragment.Text, TextColor, baseline);
                }
            }
        }

        private UiSize MeasureText(float availableTextWidth)
        {
            if (Font == null || string.IsNullOrEmpty(Text)) return new(Padding.Horizontal, Padding.Vertical);
            var layout = BuildLayout(availableTextWidth);
            return new(layout.Width + Padding.Horizontal, layout.Height + Padding.Vertical);
        }

        private TextLayout BuildLayout(float width) => Font.LayoutText(Text, width, Wrapping == UiTextWrapping.Wrap, MaxLines,
            HorizontalAlignment switch
            {
                UiHorizontalAlignment.Center => TextAlignment.Center,
                UiHorizontalAlignment.Right => TextAlignment.Right,
                UiHorizontalAlignment.Justify => TextAlignment.Justify,
                _ => TextAlignment.Left
            }, Trimming, Font.GetHeight() + LineSpacing);

        private float ResolveTextWidth(UiSize availableSize)
        {
            if (Layout.Width.HasValue)
            {
                return Math.Max(0f, Layout.Width.Value - Padding.Horizontal);
            }

            if (Wrapping == UiTextWrapping.Wrap || Trimming == TextTrimming.Ellipsis)
            {
                return Math.Max(0f, availableSize.Width - Padding.Horizontal);
            }

            return float.MaxValue;
        }

        private float GetVerticalOffset(float availableHeight, float textBlockHeight)
        {
            return VerticalAlignment switch
            {
                UiVerticalAlignment.Center => (availableHeight - textBlockHeight) * 0.5f,
                UiVerticalAlignment.Bottom => availableHeight - textBlockHeight,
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
