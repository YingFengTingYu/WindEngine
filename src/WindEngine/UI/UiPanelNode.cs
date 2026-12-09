namespace WindEngine.UI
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

        protected override void DrawSelf(Graphics g)
        {
            Rect bounds = GetAbsoluteBounds().ToRect();
            if (bounds.Width <= 0 || bounds.Height <= 0)
                return;

            if (FillColor.Alpha > 0)
            {
                g.SetColor(FillColor);
                g.FillRect(bounds);
            }

            if (DrawBorder && BorderColor.Alpha > 0)
            {
                g.SetColor(BorderColor);
                if (bounds.Width == 1 || bounds.Height == 1)
                    g.FillRect(bounds);
                else
                    // DrawRect includes the right and bottom endpoints.
                    g.DrawRect(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            }
        }
    }
}
