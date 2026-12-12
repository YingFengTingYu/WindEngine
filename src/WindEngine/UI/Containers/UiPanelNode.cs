using WindEngine.Graphics.Drawing;
using WindEngine.UI.Core;
using WindEngine.UI.Input;
using WindEngine.UI.Styling;

namespace WindEngine.UI.Containers
{
    using System;

    public class UiPanelNode : UiNode
    {
        private Color borderColor = Color.Transparent;
        private bool drawBorder;
        private Color fillColor = Color.Transparent;
        public UiPanelNode()
        {
            HitTestMode = UiHitTestMode.ChildrenOnly;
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

        public Color BorderColor
        {
            get => this.borderColor;
            set
            {
                this.borderColor = value;
                InvalidateVisual();
            }
        }

        public bool DrawBorder
        {
            get => this.drawBorder;
            set
            {
                if (this.drawBorder == value)
                {
                    return;
                }

                this.drawBorder = value;
                InvalidateVisual();
            }
        }

        public virtual void ApplyStyle(UiStyle style)
        {
            if (style == null)
            {
                throw new ArgumentNullException(nameof(style));
            }

            FillColor = style.FillColor;
            BorderColor = style.BorderColor;
            DrawBorder = style.BorderColor.Alpha > 0;
        }

        protected override void DrawSelf(DrawingContext g)
        {
            Rect bounds = GetAbsoluteBounds().ToRect();
            if (bounds.IsEmpty())
                return;

            if (FillColor.Alpha > 0)
            {
                g.SetColor(FillColor);
                g.FillRect(bounds);
            }

            if (DrawBorder && BorderColor.Alpha > 0)
            {
                g.SetColor(BorderColor);
                g.DrawRectInside(bounds);
            }
        }
    }
}
