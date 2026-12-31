using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Containers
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
        private UiPoint contentOrigin;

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
                InvalidateMeasure();
            }
        }

        /// <summary>The safe content rectangle in this node's local coordinates, after layout.</summary>
        public UiRect ContentBounds { get; private set; }

        internal override UiPoint ChildMeasureOrigin => contentOrigin;

        private UiRect ResolveContent(UiSize size)
        {
            UiRect available = new(0, 0, size.Width, size.Height);
            if (Services?.SafeAreaConstraint is not UiRect safeArea) return available;
            UiTransform transform = GetMeasureTransform();
            if (transform.ScaleX == 0 || transform.ScaleY == 0) return UiRect.Empty;
            UiPoint origin = WidgetOrigin;
            UiRect localSafeArea = transform.InverseRect(safeArea.Offset(-origin.X, -origin.Y));
            return UiServices.ConstrainToSafeArea(available, localSafeArea, IgnoredEdges);
        }

        protected override void MeasureChildren(UiSize availableSize)
        {
            UiRect content = ResolveContent(ChildMeasureSize(availableSize));
            contentOrigin = new(content.X, content.Y);
            base.MeasureChildren(new(content.Width, content.Height));
        }

        protected override void ArrangeChildren()
        {
            if (Services?.SafeAreaConstraint != null) Tree.LayoutContext.TrackPosition(this);
            ContentBounds = ResolveContent(new(Bounds.Width, Bounds.Height));
            contentOrigin = new(ContentBounds.X, ContentBounds.Y);
            UiSize size = new(ContentBounds.Width, ContentBounds.Height);
            foreach (UiNode child in Tree)
            {
                // Identical constraints hit the child's measure cache. The final transform
                // is authoritative even when the parent only moved or changed scale.
                child.Measure(size);
                child.Arrange(child.Layout.Arrange(ContentBounds, child.DesiredSize));
            }
        }

        protected override bool ContainsPoint(UiPoint point)
            => GetAbsoluteTransform().TransformRect(ContentBounds).Contains(point);
    }
}
