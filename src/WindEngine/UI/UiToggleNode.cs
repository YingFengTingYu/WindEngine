using System;
using WindEngine.Fonts;
using WindEngine.Text.Layout;

namespace WindEngine.UI
{
    public class UiToggleNode : HoverableUiNode
    {
        private Color borderColor = new(238, 214, 96, 255);
        private float boxSize = 26f;
        private Color checkColor = new(255, 244, 142, 255);
        private Image checkedImage;
        private Rect? checkedImageSourceRect;
        private Color disabledColor = new(52, 58, 64, 180);
        private Color fillColor = new(42, 54, 66, 230);
        private Font font;
        private readonly TextRunCache textRun = new();
        private Color focusColor = new(255, 236, 120, 255);
        private Color hoverColor = new(66, 88, 110, 240);
        private UiThickness padding = new(6f, 4f);
        private int pressedPointerId = int.MinValue;
        private float spacing = 8f;
        private string text = string.Empty;
        private Color textColor = Color.White;
        private Image uncheckedImage;
        private Rect? uncheckedImageSourceRect;
        public UiToggleNode()
        {
            Focusable = true;
            HitTestMode = UiHitTestMode.Self;
        }

        public bool IsChecked { get; private set; }

        public override AccessibilityInfo GetAccessibilityInfo()
        {
            return AccessibilityInfoProvider?.Invoke() ?? new AccessibilityInfo(string.IsNullOrEmpty(AccessibleName) ? Text : AccessibleName, AccessibilityRole.Toggle, Description: AccessibleDescription, Checked: IsChecked);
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

        public Color FillColor
        {
            get => this.fillColor;
            set
            {
                this.fillColor = value;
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

        public Color DisabledColor
        {
            get => this.disabledColor;
            set
            {
                this.disabledColor = value;
                InvalidateVisual();
            }
        }

        public Color BorderColor
        {
            get => this.borderColor;
            set
            {
                this.borderColor = value;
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

        public Color CheckColor
        {
            get => this.checkColor;
            set
            {
                this.checkColor = value;
                InvalidateVisual();
            }
        }

        public float BoxSize
        {
            get => this.boxSize;
            set
            {
                float newValue = Math.Max(0f, value);
                if (this.boxSize == newValue)
                {
                    return;
                }

                this.boxSize = newValue;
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

        public Image CheckedImage
        {
            get => this.checkedImage;
            set
            {
                if (this.checkedImage == value)
                {
                    return;
                }

                this.checkedImage = value;
                InvalidateMeasure();
            }
        }

        public Image UncheckedImage
        {
            get => this.uncheckedImage;
            set
            {
                if (this.uncheckedImage == value)
                {
                    return;
                }

                this.uncheckedImage = value;
                InvalidateMeasure();
            }
        }

        public Rect? CheckedImageSourceRect
        {
            get => this.checkedImageSourceRect;
            set
            {
                if (this.checkedImageSourceRect == value)
                {
                    return;
                }

                this.checkedImageSourceRect = value;
                InvalidateMeasure();
            }
        }

        public Rect? UncheckedImageSourceRect
        {
            get => this.uncheckedImageSourceRect;
            set
            {
                if (this.uncheckedImageSourceRect == value)
                {
                    return;
                }

                this.uncheckedImageSourceRect = value;
                InvalidateMeasure();
            }
        }

        public Action<UiToggleNode, bool> CheckedChanged { get; set; }

        public void SetChecked(bool isChecked)
        {
            SetChecked(isChecked, true);
        }

        public virtual void SetChecked(bool isChecked, bool notify)
        {
            if (IsChecked == isChecked)
            {
                return;
            }

            IsChecked = isChecked;
            NotifyAccessibilityChanged();
            InvalidateVisual();
            if (notify)
            {
                CheckedChanged?.Invoke(this, IsChecked);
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
            FillColor = style.NormalColor;
            HoverColor = style.HoverColor;
            FocusColor = style.FocusColor;
            BorderColor = style.BorderColor.Alpha > 0 ? style.BorderColor : BorderColor;
            if (style.Padding != UiThickness.Zero)
            {
                Padding = style.Padding;
            }
        }

        protected internal override bool OnPointerEvent(UiInputRouter inputRouter, UiPointerEvent e)
        {
            switch (e.Phase)
            {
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

        protected override bool OnActivate(UiInputRouter inputRouter)
        {
            SetChecked(!IsChecked);
            Activated?.Invoke(new UiActionContext(inputRouter, this));
            return true;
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
            UiRect boxRect = GetBoxRect();
            DrawBox(g, boxRect);
            if (Font != null && !string.IsNullOrEmpty(Text))
            {
                float textX = Padding.Left + BoxSize + Spacing;
                float textY = ((Bounds.Height + Font.LayoutAscent) * 0.5f) - 2f;
                DrawText(g, textRun.Get(Font, Text), TextColor, new UiPoint(textX, textY));
            }
        }

        private UiRect GetBoxRect()
        {
            float size = Math.Min(BoxSize, Math.Max(0f, Bounds.Height - Padding.Vertical));
            float x = Padding.Left;
            float y = (Bounds.Height - size) * 0.5f;
            return new UiRect(x, y, size, size);
        }

        private void DrawBox(Graphics g, UiRect localBoxRect)
        {
            Image image = IsChecked ? CheckedImage : UncheckedImage;
            Rect? sourceRect = IsChecked ? CheckedImageSourceRect : UncheckedImageSourceRect;
            UiRect boxRect = LocalToAbsolute(localBoxRect);
            if (image != null)
            {
                UiImageDrawing.DrawImage(g, image, sourceRect, boxRect, Color.White);
                return;
            }

            g.SetColor(!Enabled ? DisabledColor : IsHovered || this.pressedPointerId != int.MinValue ? HoverColor : FillColor);
            g.FillRect(boxRect.ToRect());
            g.SetColor(IsFocusVisible ? FocusColor : BorderColor);
            g.DrawRectInside(boxRect.ToRect());
            if (IsChecked)
            {
                DrawCheck(g, localBoxRect);
            }
        }

        protected virtual void DrawCheck(Graphics g, UiRect localBoxRect)
        {
            UiPoint left = LocalToAbsolute(new UiPoint(localBoxRect.X + (localBoxRect.Width * 0.24f), localBoxRect.Y + (localBoxRect.Height * 0.52f)));
            UiPoint middle = LocalToAbsolute(new UiPoint(localBoxRect.X + (localBoxRect.Width * 0.42f), localBoxRect.Y + (localBoxRect.Height * 0.72f)));
            UiPoint right = LocalToAbsolute(new UiPoint(localBoxRect.X + (localBoxRect.Width * 0.78f), localBoxRect.Y + (localBoxRect.Height * 0.28f)));
            g.SetColor(CheckColor);
            g.DrawLine((int)left.X, (int)left.Y, (int)middle.X, (int)middle.Y);
            g.DrawLine((int)middle.X, (int)middle.Y, (int)right.X, (int)right.Y);
        }

        private UiSize GetNaturalSize()
        {
            float width = Padding.Horizontal + BoxSize;
            float height = Padding.Vertical + BoxSize;
            if (Font != null && !string.IsNullOrEmpty(Text))
            {
                width += Spacing + textRun.Get(Font, Text).Width;
                height = Math.Max(height, Padding.Vertical + Font.LayoutHeight);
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
