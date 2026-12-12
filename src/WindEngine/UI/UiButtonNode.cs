using WindEngine.Fonts;
using WindEngine.Text;
using WindEngine.Text.Layout;

namespace WindEngine.UI
{
    using System;

    public class UiButtonNode : HoverableUiNode
    {
        private Image disabledImage;
        private Color focusColor = new(235, 211, 91, 255);
        private Font font;
        private readonly TextRunCache textRun = new();
        private Image hoverImage;
        private Color hoverColor = new(86, 124, 158, 240);
        private bool imageDrawCenter = true;
        private Rect? imageSourceRect;
        private UiThickness imageSlice = UiThickness.Zero;
        private Color imageTintColor = Color.White;
        private Color normalColor = new(66, 92, 122, 230);
        private Image normalImage;
        private UiThickness padding = new(24f, 8f);
        private Image pressedImage;
        private Color pressedColor = new(42, 64, 88, 245);
        private UiHorizontalAlignment textAlignment = UiHorizontalAlignment.Center;
        private int pressedPointerId = int.MinValue;
        private string text = string.Empty;
        private Color textColor = Color.White;
        public UiButtonNode()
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
                InvalidateVisual();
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
                InvalidateVisual();
            }
        }

        public Color NormalColor
        {
            get => this.normalColor;
            set
            {
                this.normalColor = value;
                InvalidateVisual();
            }
        }

        public Color HoverColor
        {
            get => this.hoverColor;
            set
            {
                this.hoverColor = value;
                InvalidateVisual();
            }
        }

        public Color PressedColor
        {
            get => this.pressedColor;
            set
            {
                this.pressedColor = value;
                InvalidateVisual();
            }
        }

        public Color FocusColor
        {
            get => this.focusColor;
            set
            {
                this.focusColor = value;
                InvalidateVisual();
            }
        }

        public Color TextColor
        {
            get => this.textColor;
            set
            {
                this.textColor = value;
                InvalidateVisual();
            }
        }

        public Image NormalImage
        {
            get => this.normalImage;
            set
            {
                if (this.normalImage == value)
                {
                    return;
                }

                this.normalImage = value;
                InvalidateMeasure();
            }
        }

        public Image HoverImage
        {
            get => this.hoverImage;
            set
            {
                if (this.hoverImage == value)
                {
                    return;
                }

                this.hoverImage = value;
                InvalidateMeasure();
            }
        }

        public Image PressedImage
        {
            get => this.pressedImage;
            set
            {
                if (this.pressedImage == value)
                {
                    return;
                }

                this.pressedImage = value;
                InvalidateMeasure();
            }
        }

        public Image DisabledImage
        {
            get => this.disabledImage;
            set
            {
                if (this.disabledImage == value)
                {
                    return;
                }

                this.disabledImage = value;
                InvalidateMeasure();
            }
        }

        public Rect? ImageSourceRect
        {
            get => this.imageSourceRect;
            set
            {
                if (this.imageSourceRect == value)
                {
                    return;
                }

                this.imageSourceRect = value;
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

        public Color ImageTintColor
        {
            get => this.imageTintColor;
            set
            {
                if (this.imageTintColor == value)
                {
                    return;
                }

                this.imageTintColor = value;
                InvalidateVisual();
            }
        }

        public bool ImageDrawCenter
        {
            get => this.imageDrawCenter;
            set
            {
                if (this.imageDrawCenter == value)
                {
                    return;
                }

                this.imageDrawCenter = value;
                InvalidateVisual();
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

        public UiHorizontalAlignment TextAlignment
        {
            get => textAlignment;
            set
            {
                textAlignment = value;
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
            NormalColor = style.NormalColor;
            HoverColor = style.HoverColor;
            PressedColor = style.PressedColor;
            FocusColor = style.FocusColor;
            NormalImage = style.Image;
            HoverImage = style.HoverImage;
            PressedImage = style.PressedImage;
            DisabledImage = style.DisabledImage;
            ImageSourceRect = style.ImageSourceRect;
            ImageSlice = style.ImageSlice;
            ImageTintColor = style.ImageTintColor;
            ImageDrawCenter = style.DrawImageCenter;
            if (style.Padding != UiThickness.Zero)
            {
                Padding = style.Padding;
            }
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

        protected override void OnHiddenFromTree()
        {
            this.pressedPointerId = int.MinValue;
            base.OnHiddenFromTree();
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
            UiRect bounds = GetAbsoluteBounds();
            Image backgroundImage = GetBackgroundImage();
            if (backgroundImage != null)
            {
                UiImageDrawing.DrawNineSlice(g, backgroundImage, ImageSourceRect, bounds, ImageSlice, ImageDrawCenter, ImageTintColor);
            }
            else
            {
                g.SetColor(GetFillColor());
                g.FillRect(bounds.ToRect());
            }

            g.SetColor(IsFocusVisible ? FocusColor : new Color(24, 30, 38, 255));
            g.DrawRectInside(bounds.ToRect());
            var run = GetTextRun();
            if (run == null)
            {
                return;
            }

            float textWidth = run.Width;
            float textX = TextAlignment switch
            {
                UiHorizontalAlignment.Left => Padding.Left,
                UiHorizontalAlignment.Right => Bounds.Width - Padding.Right - textWidth,
                _ => (Bounds.Width - textWidth) * 0.5f
            };
            float textY = ((Bounds.Height + Font.LayoutAscent) * 0.5f) - 2f;
            DrawText(g, run, TextColor, new UiPoint(textX, textY));
        }

        private PreparedTextRun GetTextRun() =>
            Font == null || string.IsNullOrEmpty(Text) ? null : textRun.Get(Font, Text);

        internal float MeasureTextWidth() => GetTextRun()?.Width ?? 0;

        private Image GetBackgroundImage()
        {
            if (!Enabled && DisabledImage != null)
            {
                return DisabledImage;
            }

            if (this.pressedPointerId != int.MinValue && PressedImage != null)
            {
                return PressedImage;
            }

            if ((IsHovered || IsFocusVisible) && HoverImage != null)
            {
                return HoverImage;
            }

            return NormalImage;
        }

        private Color GetFillColor()
        {
            if (this.pressedPointerId != int.MinValue)
            {
                return PressedColor;
            }

            return IsHovered || IsFocusVisible ? HoverColor : NormalColor;
        }

        private UiSize GetNaturalSize()
        {
            float width = 0f;
            float height = 0f;
            Image backgroundImage = NormalImage ?? HoverImage ?? PressedImage ?? DisabledImage;
            if (backgroundImage != null)
            {
                Rect source = ImageSourceRect ?? new Rect(0, 0, backgroundImage.Width, backgroundImage.Height);
                width = Math.Max(width, source.Width);
                height = Math.Max(height, source.Height);
            }

            if (GetTextRun() is { } run)
            {
                width = Math.Max(width, run.Width + Padding.Horizontal);
                height = Math.Max(height, Font.LayoutHeight + Padding.Vertical);
            }

            return new UiSize(width, height);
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
