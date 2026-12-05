namespace WindEngine.UI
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

        public Font Font { get; set; }

        public void Show(string message, UiNoticeKind kind = UiNoticeKind.Information, TimeSpan? duration = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(message);
            double seconds = duration?.TotalSeconds ?? 3d;
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seconds, nameof(duration));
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

        protected override void ArrangeChildren()
        {
            float width = Math.Clamp(Bounds.Width - Spacing * 2, 0, MaximumToastWidth);
            float bottom = Math.Max(0, Bounds.Height - Spacing);
            for (int i = notices.Count - 1; i >= 0; i--)
            {
                UiInfoBarNode node = notices[i].Node;
                node.Measure(new UiSize(width, bottom));
                bottom -= node.DesiredSize.Height;
                node.Arrange(new UiRect(Math.Max(0, Bounds.Width - Spacing - width), bottom, width, node.DesiredSize.Height));
                bottom -= Spacing;
            }
        }

        protected override void DrawChildren(Graphics g)
        {
            Graphics clipped = Graphics.GetNew(g);
            try
            {
                clipped.ClipRect(GetAbsoluteBounds().ToRect());
                base.DrawChildren(clipped);
            }
            finally
            {
                clipped.PrepareForReuse();
            }
        }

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
