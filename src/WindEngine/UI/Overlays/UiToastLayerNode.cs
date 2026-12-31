using WindEngine.Fonts;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Overlays
{
    /// <summary>Place above a page, inside its safe area, to show temporary in-game notices.</summary>
    public sealed class UiToastLayerNode : UiNode
    {
        private const int VisibleLimit = 3;
        private const float Spacing = 8f;
        private const float MaximumToastWidth = 320f;
        private readonly List<Toast> notices = new();

        private sealed class Toast(UiInfoBarNode node, double duration)
        {
            public UiInfoBarNode Node { get; } = node;
            public double Duration { get; } = duration;
            public double? StartedAt { get; set; }
        }

        public UiToastLayerNode()
        {
            Layout = UiLayoutSpec.Fill();
            HitTestMode = UiHitTestMode.None;
            ZIndex = int.MaxValue - 1;
        }

        public Font? Font { get; set; }

        public void Show(string message, UiNoticeKind kind = UiNoticeKind.Information, TimeSpan? duration = null)
        {
            BclCompat.ThrowIfNullOrWhiteSpace(message);
            double seconds = duration?.TotalSeconds ?? 3d;
            BclCompat.ThrowIfNegativeOrZero(seconds, nameof(duration));
            if (notices.Count == VisibleLimit)
            {
                RemoveAt(0);
            }

            UiInfoBarNode node = Add(new UiInfoBarNode { Text = message, Kind = kind, Font = Font, HitTestMode = UiHitTestMode.None });
            notices.Add(new Toast(node, seconds));
        }

        public void Clear()
        {
            notices.Clear();
            ClearChildren();
        }

        internal override void UpdateTime(double now)
        {
            for (int i = notices.Count - 1; i >= 0; i--)
            {
                Toast notice = notices[i];
                notice.StartedAt ??= now;
                if (now - notice.StartedAt.Value >= notice.Duration)
                {
                    RemoveAt(i);
                }
            }
        }

        protected override void MeasureChildren(UiSize availableSize) =>
            LayoutNotices(ChildMeasureSize(availableSize), arrange: false);

        protected override void ArrangeChildren() => LayoutNotices(new(Bounds.Width, Bounds.Height), arrange: true);

        private void LayoutNotices(UiSize size, bool arrange)
        {
            float width = Math.Clamp(size.Width - Spacing * 2, 0, MaximumToastWidth);
            float bottom = Math.Max(0, size.Height - Spacing);
            for (int i = notices.Count - 1; i >= 0; i--)
            {
                UiInfoBarNode node = notices[i].Node;
                node.Measure(new UiSize(width, bottom));
                bottom -= node.DesiredSize.Height;
                if (arrange) node.Arrange(new UiRect(Math.Max(0, size.Width - Spacing - width), bottom, width, node.DesiredSize.Height));
                bottom -= Spacing;
            }
        }

        protected override bool ClipChildren => true;

        public override void OnUnreachable()
        {
            Clear();
            base.OnUnreachable();
        }

        private void RemoveAt(int index)
        {
            UiInfoBarNode node = notices[index].Node;
            notices.RemoveAt(index);
            RemoveChild(node);
        }
    }
}
