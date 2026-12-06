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

        private VerticalColumnOrder? verticalColumns;
        public VerticalColumnOrder? VerticalColumns
        {
            get => verticalColumns;
            set { if (verticalColumns != value) { verticalColumns = value; InvalidateMeasure(); } }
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

        protected internal override void CollectLayoutFonts(Action<Font> collect) => collect(Font);

        protected override UiSize MeasureSelf(UiSize availableSize)
        {
            UiSize naturalSize;
            if (VerticalColumns is { } order && Font is TrueTypeFont vertical)
            {
                float heightLimit = ClampSize(Layout.Height ?? availableSize.Height, Layout.MinHeight, Layout.MaxHeight);
                var layout = BuildVerticalLayout(vertical, Math.Max(0, heightLimit - Padding.Vertical), order);
                naturalSize = new(layout.Width + Padding.Horizontal, layout.Height + Padding.Vertical);
            }
            else naturalSize = MeasureText(ResolveTextWidth(availableSize));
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

            if (VerticalColumns is { } order && Font is TrueTypeFont vertical)
            {
                DrawVertical(g, vertical, order);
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
                        DrawText(g, fragment.Prepared, ShadowColor, new(baseline.X + ShadowOffset.X, baseline.Y + ShadowOffset.Y));
                    DrawText(g, fragment.Prepared, TextColor, baseline);
                }
            }
        }

        private void DrawVertical(Graphics g, TrueTypeFont font, VerticalColumnOrder order)
        {
            float limit = Math.Max(0, Bounds.Height - Padding.Vertical);
            var layout = BuildVerticalLayout(font, limit, order);
            float room = Bounds.Width - Padding.Horizontal - layout.Width;
            float x = Padding.Left + (HorizontalAlignment == UiHorizontalAlignment.Right ? room : HorizontalAlignment == UiHorizontalAlignment.Center ? room / 2 : 0);
            float y = Padding.Top + GetVerticalOffset(limit, layout.Height);
            UiTransform transform = GetAbsoluteTransform();
            if (transform.ScaleX <= 0 || transform.ScaleY <= 0) return;
            void Draw(UiPoint point, Color color)
            {
                var screen = transform.TransformPoint(point);
                font.DrawVertical(g, layout, screen.X, screen.Y, color, transform.ScaleX, transform.ScaleY);
            }
            if (ShadowColor.Alpha > 0) Draw(new(x + ShadowOffset.X, y + ShadowOffset.Y), ShadowColor);
            Draw(new(x, y), TextColor);
        }

        private UiSize MeasureText(float availableTextWidth)
        {
            if (Font == null || string.IsNullOrEmpty(Text)) return new(Padding.Horizontal, Padding.Vertical);
            var layout = BuildLayout(availableTextWidth);
            return new(layout.Width + Padding.Horizontal, layout.Height + Padding.Vertical);
        }

        private readonly record struct VerticalLayoutKey(TrueTypeFont Font, string Text, float Height,
            int MaxLines, VerticalColumnOrder Order, TextTrimming Trimming, int Revision)
        {
            internal bool Matches(in VerticalLayoutKey key) => Font == key.Font && Text == key.Text &&
                Height == key.Height && MaxLines == key.MaxLines && Order == key.Order &&
                Trimming == key.Trimming && Revision == key.Revision;
        }

        private (VerticalLayoutKey Key, VerticalTextLayout Layout) recentVertical, previousVertical;
        internal VerticalTextLayout BuildVerticalLayout(TrueTypeFont font, float height, VerticalColumnOrder order)
        {
            var key = new VerticalLayoutKey(font, Text, height, MaxLines, order, Trimming, font.MetricsVersion);
            if (recentVertical.Layout != null && recentVertical.Key.Matches(key)) return recentVertical.Layout;
            if (previousVertical.Layout != null && previousVertical.Key.Matches(key))
            {
                (recentVertical, previousVertical) = (previousVertical, recentVertical);
                return recentVertical.Layout;
            }
            var layout = font.LayoutVerticalText(Text, height, MaxLines, order, Trimming);
            previousVertical = recentVertical;
            recentVertical = (key, layout);
            return layout;
        }

        private readonly record struct LayoutKey(Font Font, string Text, float Width, int MaxLines,
            UiTextWrapping Wrap, UiHorizontalAlignment Alignment, TextTrimming Trim, float Spacing,
            int Height, int Ascent, int Revision, float ScaleX, float ScaleY, int CharacterOffset)
        {
            // Explicit comparisons also avoid generic enum-comparer boxing in the Wasm interpreter.
            internal bool Matches(in LayoutKey k) => Font == k.Font && Text == k.Text && Width == k.Width &&
                MaxLines == k.MaxLines && Wrap == k.Wrap && Alignment == k.Alignment && Trim == k.Trim &&
                Spacing == k.Spacing && Height == k.Height && Ascent == k.Ascent && Revision == k.Revision &&
                ScaleX == k.ScaleX && ScaleY == k.ScaleY && CharacterOffset == k.CharacterOffset;
        }

        // Measuring the natural width and drawing the arranged width can alternate every frame.
        private (LayoutKey Key, TextLayout Layout) recent, previous;
        internal TextLayout BuildLayout(float width)
        {
            var tt = Font as TrueTypeFont;
            var key = new LayoutKey(Font, Text, width, MaxLines, Wrapping, HorizontalAlignment, Trimming,
                LineSpacing, Font.GetHeight(), Font.GetAscent(), Font.MetricsVersion,
                tt?.ScaleX ?? 1, tt?.ScaleY ?? 1, tt?.CharacterOffsetMagic ?? 0);
            if (recent.Layout != null && recent.Key.Matches(key)) return recent.Layout;
            if (previous.Layout != null && previous.Key.Matches(key))
            {
                (recent, previous) = (previous, recent);
                return recent.Layout;
            }
            var alignment = HorizontalAlignment switch
            {
                UiHorizontalAlignment.Center => TextAlignment.Center,
                UiHorizontalAlignment.Right => TextAlignment.Right,
                UiHorizontalAlignment.Justify => TextAlignment.Justify,
                _ => TextAlignment.Left
            };
            var layout = TextLineBreaker.Layout(Font, Text, width, Wrapping == UiTextWrapping.Wrap, MaxLines,
                alignment, Trimming, Font.LayoutHeight + LineSpacing, dictionaryBreaks: Services?.Render.DictionaryBreaks);
            previous = recent;
            recent = (key, layout);
            return layout;
        }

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
