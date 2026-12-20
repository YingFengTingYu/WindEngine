using WindEngine.Graphics.Drawing;
using WindEngine.Fonts;
using WindEngine.Text.Layout;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;
using WindEngine.UI.Styling;

namespace WindEngine.UI.Controls
{
    using System;

    public class UiTextNode : UiNode
    {
        private Font font;
        private readonly TextRunCache textRun = new();
        private UiHorizontalAlignment horizontalAlignment = UiHorizontalAlignment.Left;
        private string text = string.Empty;
        private Color textColor = Color.White;
        public UiTextNode()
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
                InvalidateVisual();
            }
        }

        public Font? Font
        {
            get => this.font;
            set
            {
                if (this.font == value)
                {
                    return;
                }

                this.font = value;
                InvalidateVisual();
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

        public void ApplyStyle(UiStyle style)
        {
            if (style == null)
            {
                throw new ArgumentNullException(nameof(style));
            }

            Font = style.Font ?? Font;
            TextColor = style.TextColor;
        }

        protected override void DrawSelf(DrawingContext g)
        {
            if (Font == null || string.IsNullOrEmpty(Text))
            {
                return;
            }

            float textX = 0f;
            if (HorizontalAlignment == UiHorizontalAlignment.Center)
            {
                textX = (Bounds.Width - textRun.Get(Font, Text).Width) * 0.5f;
            }
            else if (HorizontalAlignment == UiHorizontalAlignment.Right)
            {
                textX = Bounds.Width - textRun.Get(Font, Text).Width;
            }

            float textY = ((Bounds.Height + Font.LayoutAscent) * 0.5f) - 2f;
            DrawText(g, textRun.Get(Font, Text), TextColor, new UiPoint(textX, textY));
        }
    }
}
