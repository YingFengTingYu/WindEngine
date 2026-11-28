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

            List<string> lines = BuildLines(Math.Max(0f, Bounds.Width - Padding.Horizontal));
            if (lines.Count == 0)
            {
                return;
            }

            float lineHeight = Font.GetHeight();
            float textBlockHeight = (lines.Count * lineHeight) + ((lines.Count - 1) * LineSpacing);
            float y = Padding.Top + GetVerticalOffset(Bounds.Height - Padding.Vertical, textBlockHeight);
            foreach (string line in lines)
            {
                float lineWidth = Font.StringWidth(line);
                float x = Padding.Left + GetHorizontalOffset(Bounds.Width - Padding.Horizontal, lineWidth);
                UiPoint textBaseline = new(x, y + Font.GetAscent());
                if (ShadowColor.Alpha > 0)
                {
                    DrawText(g, Font, line, ShadowColor, new UiPoint(textBaseline.X + ShadowOffset.X, textBaseline.Y + ShadowOffset.Y));
                }

                DrawText(g, Font, line, TextColor, textBaseline);
                y += lineHeight + LineSpacing;
            }
        }

        private UiSize MeasureText(float availableTextWidth)
        {
            if (Font == null || string.IsNullOrEmpty(Text))
            {
                return new UiSize(Padding.Horizontal, Padding.Vertical);
            }

            List<string> lines = BuildLines(availableTextWidth);
            float width = 0f;
            foreach (string line in lines)
            {
                width = Math.Max(width, Font.StringWidth(line));
            }

            float lineHeight = Font.GetHeight();
            float height = lines.Count == 0 ? 0f : (lines.Count * lineHeight) + ((lines.Count - 1) * LineSpacing);
            return new UiSize(width + Padding.Horizontal, height + Padding.Vertical);
        }

        private List<string> BuildLines(float availableTextWidth)
        {
            return TextLineBreaker.Wrap(Text, Font, Wrapping == UiTextWrapping.Wrap ? availableTextWidth : float.MaxValue, MaxLines);
        }

        private float ResolveTextWidth(UiSize availableSize)
        {
            if (Layout.Width.HasValue)
            {
                return Math.Max(0f, Layout.Width.Value - Padding.Horizontal);
            }

            if (Wrapping == UiTextWrapping.Wrap)
            {
                return Math.Max(0f, availableSize.Width - Padding.Horizontal);
            }

            return float.MaxValue;
        }

        private float GetHorizontalOffset(float availableWidth, float lineWidth)
        {
            return HorizontalAlignment switch
            {
                UiHorizontalAlignment.Center => (availableWidth - lineWidth) * 0.5f,
                UiHorizontalAlignment.Right => availableWidth - lineWidth,
                _ => 0f
            };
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
