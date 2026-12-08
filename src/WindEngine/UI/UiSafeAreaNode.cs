namespace WindEngine.UI
{
    /// <summary>Identifies the edges of the window's safe area.</summary>
    [Flags]
    public enum UiSafeAreaEdges
    {
        None = 0,
        Left = 1,
        Top = 2,
        Right = 4,
        Bottom = 8,
        All = Left | Top | Right | Bottom
    }

    /// <summary>Arranges children within the selected edges of the window's safe area.</summary>
    public sealed class UiSafeAreaNode : UiNode
    {
        private UiSafeAreaEdges ignoredEdges;

        public UiSafeAreaNode()
        {
            Layout = UiLayoutSpec.Fill();
        }

        /// <summary>The edges where children may extend to this node's bounds. The default respects all edges.</summary>
        public UiSafeAreaEdges IgnoredEdges
        {
            get => ignoredEdges;
            set
            {
                if (ignoredEdges == value) return;
                ignoredEdges = value;
                InvalidateArrange();
            }
        }

        /// <summary>The safe content rectangle in this node's local coordinates, after layout.</summary>
        public UiRect ContentBounds { get; private set; }

        protected override void ArrangeChildren()
        {
            UiRect available = new(0f, 0f, Bounds.Width, Bounds.Height);
            UiRect previous = ContentBounds;
            ContentBounds = available;
            if (Services?.SafeAreaConstraint is UiRect safeArea)
            {
                UiPoint origin = WidgetOrigin;
                UiTransform transform = GetAbsoluteTransform();
                if (transform.ScaleX == 0 || transform.ScaleY == 0)
                    ContentBounds = UiRect.Empty;
                else
                {
                    UiRect localSafeArea = new(
                        (safeArea.X - origin.X - transform.OffsetX) / transform.ScaleX,
                        (safeArea.Y - origin.Y - transform.OffsetY) / transform.ScaleY,
                        safeArea.Width / transform.ScaleX, safeArea.Height / transform.ScaleY);
                    ContentBounds = UiServices.ConstrainToSafeArea(available, localSafeArea, IgnoredEdges);
                }
            }

            foreach (UiNode child in Children)
            {
                if (ContentBounds.Width != available.Width || ContentBounds.Height != available.Height ||
                    ContentBounds.Width != previous.Width || ContentBounds.Height != previous.Height)
                    child.Measure(new UiSize(ContentBounds.Width, ContentBounds.Height));
                UiRect childBounds = child.Layout.Arrange(ContentBounds, child.DesiredSize);
                child.Arrange(AvoidRoundedCorners(child, childBounds));
            }
        }

        private UiRect AvoidRoundedCorners(UiNode child, UiRect bounds)
        {
            if (Services?.RoundedCorners is not { } corners || corners == default || bounds.Width <= 0 || bounds.Height <= 0)
                return bounds;

            UiPoint origin = WidgetOrigin;
            UiTransform parent = GetAbsoluteTransform();
            parent = parent with { OffsetX = parent.OffsetX + origin.X, OffsetY = parent.OffsetY + origin.Y };
            if (parent.ScaleX == 0 || parent.ScaleY == 0) return bounds;
            UiTransform childTransform = parent.Append(bounds, child.ScaleX, child.ScaleY, child.ScalePivot);
            UiRect screenBounds = childTransform.TransformRect(new UiRect(0, 0, bounds.Width, bounds.Height));
            UiRect available = parent.TransformRect(ContentBounds);
            UiRect adjusted = Services.AvoidRoundedCorners(screenBounds, available, IgnoredEdges);
            return bounds.Offset((adjusted.X - screenBounds.X) / parent.ScaleX, (adjusted.Y - screenBounds.Y) / parent.ScaleY);
        }

        protected override bool ContainsPoint(UiPoint point)
            => GetAbsoluteTransform().TransformRect(ContentBounds).Contains(point);
    }
}
