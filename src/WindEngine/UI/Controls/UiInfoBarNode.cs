using WindEngine.Graphics.Drawing;
using WindEngine.Fonts;
using WindEngine.UI.Containers;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Controls
{
    public enum UiNoticeKind
    {
        Information,
        Success,
        Warning,
        Error
    }

    /// <summary>An inline status message with optional action and dismissal buttons.</summary>
    public sealed class UiInfoBarNode : UiPanelNode
    {
        private const float AccentWidth = 3f;
        private const float Gap = 6f;
        private readonly UiLabelNode message;
        private readonly UiWrapPanelNode buttons;
        private UiNoticeKind kind;
        private float measuredContentWidth = -1;

        public UiInfoBarNode()
        {
            Layout = new UiLayoutSpec { HorizontalAlignment = UiHorizontalAlignment.Stretch };
            FillColor = new Color(32, 38, 48);
            BorderColor = new Color(24, 30, 38);
            DrawBorder = true;
            message = Add(new UiLabelNode { Layout = new(), LimitToAvailableWidth = true, Wrapping = UiTextWrapping.Wrap });
            buttons = Add(new UiWrapPanelNode { ColumnSpacing = Gap, RowSpacing = Gap });
            ActionButton = buttons.Add(CreateButton());
            DismissButton = buttons.Add(CreateButton());
            DismissButton.Text = "×";
            DismissButton.AccessibleName = "Dismiss";
            DismissButton.Activated = _ => Dismiss();
        }

        public UiButtonNode ActionButton { get; }
        public UiButtonNode DismissButton { get; }
        public event Action<UiInfoBarNode>? Dismissed;

        public string Text
        {
            get => message.Text;
            set
            {
                message.Text = value;
                NotifyAccessibilityChanged();
            }
        }

        public Font? Font
        {
            get => message.Font;
            set => message.Font = ActionButton.Font = DismissButton.Font = value;
        }

        public Color TextColor { get => message.TextColor; set => message.TextColor = value; }
        public Color? AccentColor { get; set; }

        public UiNoticeKind Kind
        {
            get => kind;
            set
            {
                kind = value;
                InvalidateVisual();
            }
        }

        public void Dismiss()
        {
            if (!Visible)
            {
                return;
            }

            Visible = false;
            Dismissed?.Invoke(this);
        }

        public override AccessibilityInfo GetAccessibilityInfo() => AccessibilityInfoProvider?.Invoke() ??
            new AccessibilityInfo(string.IsNullOrEmpty(AccessibleName) ? Text : AccessibleName, Description: AccessibleDescription);

        protected override void MeasureChildren(UiSize availableSize)
        {
            availableSize = ChildMeasureSize(availableSize);
            UiSize inner = new(ContentWidth(availableSize.Width), availableSize.Height);
            measuredContentWidth = inner.Width;
            message.Measure(inner);
            buttons.Measure(inner);
        }

        protected override UiSize MeasureSelfAfterChildren(UiSize availableSize, UiSize measuredSize)
        {
            float width = Math.Min(measuredSize.Width, Math.Max(message.DesiredSize.Width,
                buttons.DesiredSize.Height > 0 ? buttons.DesiredSize.Width : 0f) + 2 * Gap + AccentWidth);
            float height = message.DesiredSize.Height + 2 * Gap + (buttons.DesiredSize.Height > 0 ? Gap + buttons.DesiredSize.Height : 0f);
            return new UiSize(Layout.Width.HasValue || Layout.StretchesWidth ? measuredSize.Width :
                UiLayoutSpec.ClampSize(width, Layout.MinWidth, Layout.MaxWidth),
                Layout.Height.HasValue || Layout.StretchesHeight ? measuredSize.Height :
                UiLayoutSpec.ClampSize(height, Layout.MinHeight, Layout.MaxHeight));
        }

        protected override void ArrangeChildren()
        {
            float width = ContentWidth(Bounds.Width);
            if (measuredContentWidth != width)
            {
                MeasureChildren(new(Bounds.Width, Bounds.Height));
            }

            message.Arrange(new UiRect(Gap + AccentWidth, Gap, message.DesiredSize.Width, message.DesiredSize.Height));
            buttons.Arrange(new UiRect(Gap + AccentWidth, 2 * Gap + message.DesiredSize.Height, width, buttons.DesiredSize.Height));
        }

        private static float ContentWidth(float width) => Math.Max(0f, width - 2 * Gap - AccentWidth);

        protected override void DrawSelf(DrawingContext g)
        {
            base.DrawSelf(g);
            Color accent = AccentColor ?? Kind switch
            {
                UiNoticeKind.Success => new Color(102, 174, 135),
                UiNoticeKind.Warning => new Color(235, 211, 91),
                UiNoticeKind.Error => new Color(212, 112, 112),
                _ => new Color(92, 162, 208)
            };
            UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(new UiRect(0, 0, Math.Min(Bounds.Width, AccentWidth), Bounds.Height)), accent);
        }

        private static UiButtonNode CreateButton() => new UiMenuButtonNode
        {
            Layout = new UiLayoutSpec { MinWidth = 24, MinHeight = 24 },
            Padding = new UiThickness(8, 4),
            Visible = false
        };
    }
}
