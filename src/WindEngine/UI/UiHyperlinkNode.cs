using System;

namespace WindEngine.UI
{
    public class UiHyperlinkNode : HoverableUiNode
    {
        private Color disabledColor = new(140, 140, 140, 180);
        private Font font;
        private readonly TextRunCache textRun = new();
        private Color focusColor = new(255, 236, 120, 255);
        private UiHorizontalAlignment horizontalAlignment = UiHorizontalAlignment.Center;
        private Color hoverTextColor = new(255, 244, 142, 255);
        private int pressedPointerId = int.MinValue;
        private string text = string.Empty;
        private Color textColor = Color.White;
        private int underlineOffset = 3;
        private int underlineSize = 1;
        public UiHyperlinkNode()
        {
            Focusable = true;
            HitTestMode = UiHitTestMode.Self;
        }

        public override AccessibilityInfo GetAccessibilityInfo()
        {
            return AccessibilityInfoProvider?.Invoke() ?? new AccessibilityInfo(string.IsNullOrEmpty(AccessibleName) ? Text : AccessibleName, AccessibilityRole.Button, Description: AccessibleDescription);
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

        public Color HoverTextColor
        {
            get => this.hoverTextColor;
            set
            {
                if (this.hoverTextColor == value)
                {
                    return;
                }

                this.hoverTextColor = value;
                InvalidateVisual();
            }
        }

        public Color FocusColor
        {
            get => this.focusColor;
            set
            {
                if (this.focusColor == value)
                {
                    return;
                }

                this.focusColor = value;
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

        public Color DisabledColor
        {
            get => this.disabledColor;
            set
            {
                if (this.disabledColor == value)
                {
                    return;
                }

                this.disabledColor = value;
                InvalidateVisual();
            }
        }

        public int UnderlineOffset
        {
            get => this.underlineOffset;
            set
            {
                int newValue = Math.Max(0, value);
                if (this.underlineOffset == newValue)
                {
                    return;
                }

                this.underlineOffset = newValue;
                InvalidateVisual();
            }
        }

        public int UnderlineSize
        {
            get => this.underlineSize;
            set
            {
                int newValue = Math.Max(0, value);
                if (this.underlineSize == newValue)
                {
                    return;
                }

                this.underlineSize = newValue;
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
            HoverTextColor = style.HoverColor;
            FocusColor = style.FocusColor;
        }

        protected internal override bool OnPointerEvent(UiInputRouter inputRouter, UiPointerEvent e)
        {
            switch (e.Phase)
            {
                case UiPointerPhase.Wheel:
                    return false;
                case UiPointerPhase.Down:
                    this.pressedPointerId = e.PointerId;
                    Press(inputRouter);
                    InvalidateVisual();
                    return true;
                case UiPointerPhase.Up:
                    bool shouldActivate = this.pressedPointerId == e.PointerId && GetAbsoluteBounds().Contains(e.Position);
                    this.pressedPointerId = int.MinValue;
                    InvalidateVisual();
                    if (shouldActivate)
                    {
                        Activate(inputRouter);
                    }

                    return true;
                case UiPointerPhase.Cancel:
                    if (this.pressedPointerId == e.PointerId)
                    {
                        this.pressedPointerId = int.MinValue;
                        InvalidateVisual();
                    }

                    return true;
                default:
                    return true;
            }
        }

        protected internal override void CollectLayoutFonts(Action<Font> collect) => collect(Font);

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
            if (Font == null || string.IsNullOrEmpty(Text))
            {
                return;
            }

            Color color = GetDrawColor();
            float textWidth = textRun.Get(Font, Text).Width;
            float x = GetHorizontalOffset(textWidth);
            float baselineY = ((Bounds.Height + Font.LayoutAscent) * 0.5f) - 1f;
            Graphics clippedGraphics = Graphics.GetNew(g);
            try
            {
                clippedGraphics.ClipRect(GetAbsoluteBounds().ToRect());
                DrawText(clippedGraphics, textRun.Get(Font, Text), color, new UiPoint(x, baselineY));
                if (UnderlineSize > 0)
                {
                    UiRect underline = LocalToAbsolute(new UiRect(x, baselineY + UnderlineOffset, textWidth, UnderlineSize));
                    UiImageDrawing.FillRectMatrix(clippedGraphics, underline, color);
                }
            }
            finally
            {
                clippedGraphics.PrepareForReuse();
            }
        }

        private Color GetDrawColor()
        {
            if (!Enabled)
            {
                return DisabledColor;
            }

            return IsHovered || IsFocusVisible || this.pressedPointerId != int.MinValue ? HoverTextColor : TextColor;
        }

        private float GetHorizontalOffset(float textWidth)
        {
            float availableWidth = Math.Max(0f, Bounds.Width);
            return HorizontalAlignment switch
            {
                UiHorizontalAlignment.Right => Math.Max(0f, availableWidth - textWidth),
                UiHorizontalAlignment.Left or UiHorizontalAlignment.Stretch => 0f,
                _ => Math.Max(0f, (availableWidth - textWidth) * 0.5f)
            };
        }

        private UiSize GetNaturalSize()
        {
            if (Font == null || string.IsNullOrEmpty(Text))
            {
                return UiSize.Zero;
            }

            return new UiSize(textRun.Get(Font, Text).Width + 4f, Font.LayoutHeight + UnderlineOffset + UnderlineSize + 2f);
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
