namespace WindEngine.UI
{
    /// <summary>Two panes separated by a pointer- and navigation-adjustable divider.</summary>
    public sealed class UiSplitViewNode : UiPanelNode
    {
        private const float DividerSize = 8f;
        private UiOrientation orientation;
        private float ratio = 0.5f;
        private float firstMinimumSize = 32f;
        private float secondMinimumSize = 32f;

        public UiSplitViewNode()
        {
            Layout = UiLayoutSpec.Fill();
            FirstPane = Add(new Pane());
            SecondPane = Add(new Pane());
            Divider = Add(new Splitter(this));
        }

        public UiPanelNode FirstPane { get; }
        public UiPanelNode SecondPane { get; }
        public UiNode Divider { get; }
        public Color DividerColor { get; set; } = new Color(66, 92, 122);
        public Color DividerHoverColor { get; set; } = new Color(92, 162, 208);
        public Color DividerFocusColor { get; set; } = new Color(235, 211, 91);
        public event Action<UiSplitViewNode, float> RatioChanged;

        public UiOrientation Orientation
        {
            get => orientation;
            set
            {
                orientation = value;
                InvalidateMeasure();
            }
        }

        public float Ratio
        {
            get => ratio;
            set
            {
                if (!float.IsFinite(value))
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }

                float next = Math.Clamp(value, 0f, 1f);
                if (next != ratio)
                {
                    ratio = next;
                    InvalidateArrange();
                    Divider.NotifyAccessibilityChanged();
                    RatioChanged?.Invoke(this, ratio);
                }
            }
        }

        public float FirstMinimumSize { get => firstMinimumSize; set => SetMinimum(ref firstMinimumSize, value); }
        public float SecondMinimumSize { get => secondMinimumSize; set => SetMinimum(ref secondMinimumSize, value); }

        protected override UiSize MeasureSelf(UiSize availableSize) =>
            new UiSize(UiLayoutSpec.ClampSize(Layout.Width ?? availableSize.Width, Layout.MinWidth, Layout.MaxWidth),
                UiLayoutSpec.ClampSize(Layout.Height ?? availableSize.Height, Layout.MinHeight, Layout.MaxHeight));

        protected override void MeasureChildren(UiSize availableSize) => LayoutPanes(availableSize, arrange: false);

        protected override void ArrangeChildren() => LayoutPanes(new UiSize(Bounds.Width, Bounds.Height), arrange: true);

        private bool IsHorizontal => Orientation == UiOrientation.Horizontal;

        private void SetMinimum(ref float minimum, float value)
        {
            if (!float.IsFinite(value) || value < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            minimum = value;
            InvalidateMeasure();
        }

        private void LayoutPanes(UiSize size, bool arrange)
        {
            float length = IsHorizontal ? size.Width : size.Height;
            float cross = IsHorizontal ? size.Height : size.Width;
            float bar = Math.Min(length, DividerSize);
            float usable = length - bar;
            float first = ConstrainFirst(usable, usable * Ratio);
            LayoutPart(FirstPane, 0f, first, cross, arrange);
            LayoutPart(Divider, first, bar, cross, arrange);
            LayoutPart(SecondPane, first + bar, usable - first, cross, arrange);
        }

        private void LayoutPart(UiNode part, float start, float length, float cross, bool arrange)
        {
            UiSize size = IsHorizontal ? new UiSize(length, cross) : new UiSize(cross, length);
            if (!arrange || part.IsMeasureDirty || part.Bounds.Width != size.Width || part.Bounds.Height != size.Height)
            {
                part.Measure(size);
            }

            if (arrange)
            {
                part.Arrange(IsHorizontal ? new UiRect(start, 0f, size.Width, size.Height) : new UiRect(0f, start, size.Width, size.Height));
            }
        }

        private float ConstrainFirst(float usable, float requested)
        {
            double minimumTotal = (double)FirstMinimumSize + SecondMinimumSize;
            return minimumTotal > usable ? (float)(usable * (FirstMinimumSize / minimumTotal)) :
                Math.Clamp(requested, FirstMinimumSize, usable - SecondMinimumSize);
        }

        private float DividerStart => IsHorizontal ? Divider.Bounds.X : Divider.Bounds.Y;
        private float UsableLength => Math.Max(0f, (IsHorizontal ? Bounds.Width : Bounds.Height) - DividerSize);

        private float PointerCoordinate(UiPoint point)
        {
            UiPoint local = AbsoluteToLocal(point);
            return IsHorizontal ? local.X : local.Y;
        }

        private void Resize(float coordinate)
        {
            float usable = UsableLength;
            if (usable > 0f && (double)FirstMinimumSize + SecondMinimumSize < usable)
            {
                Ratio = ConstrainFirst(usable, coordinate) / usable;
            }
        }

        private sealed class Splitter : UiNode
        {
            private readonly UiSplitViewNode owner;
            private (UiPointerKind Kind, int Id)? pointer;
            private float grabOffset;

            public Splitter(UiSplitViewNode owner)
            {
                this.owner = owner;
                Layout = UiLayoutSpec.Fill();
                Focusable = true;
                HitTestMode = UiHitTestMode.Self;
                AccessibleName = "Divider";
            }

            internal override bool SuppressesAncestorDragScroll => true;

            public override AccessibilityInfo GetAccessibilityInfo() => AccessibilityInfoProvider?.Invoke() ??
                new AccessibilityInfo(AccessibleName, AccessibilityRole.Slider,
                    (owner.UsableLength > 0f ? owner.DividerStart / owner.UsableLength : 0f).ToString("P0", Services?.Localization.NumberFormat), AccessibleDescription);

            protected internal override bool OnPointerEvent(UiInputRouter router, UiPointerEvent e)
            {
                if (e.Phase == UiPointerPhase.Down && e.Button == UiPointerButton.Primary && pointer == null)
                {
                    pointer = (e.Kind, e.PointerId);
                    grabOffset = owner.PointerCoordinate(e.Position) - owner.DividerStart;
                    InvalidateVisual();
                    return true;
                }

                if (pointer != (e.Kind, e.PointerId))
                {
                    return false;
                }

                if (e.Phase == UiPointerPhase.Move || e.Phase == UiPointerPhase.Up && e.Button == UiPointerButton.Primary)
                {
                    owner.Resize(owner.PointerCoordinate(e.Position) - grabOffset);
                }

                if (e.Phase is UiPointerPhase.Up or UiPointerPhase.Cancel)
                {
                    pointer = null;
                    InvalidateVisual();
                }

                return true;
            }

            protected internal override bool OnCommand(UiInputRouter router, UiCommand command)
            {
                float step = command == (owner.IsHorizontal ? UiCommand.MoveLeft : UiCommand.MoveUp) ? -12f :
                    command == (owner.IsHorizontal ? UiCommand.MoveRight : UiCommand.MoveDown) ? 12f : 0f;
                if (step == 0f)
                {
                    return base.OnCommand(router, command);
                }

                float usable = owner.UsableLength;
                owner.Resize(owner.ConstrainFirst(usable, owner.Ratio * usable) + step);
                return true;
            }

            protected override void DrawSelf(Graphics g)
            {
                float width = Math.Min(2f, Bounds.Width);
                float height = Math.Min(2f, Bounds.Height);
                UiRect line = owner.IsHorizontal ? new UiRect((Bounds.Width - width) * 0.5f, 0f, width, Bounds.Height) :
                    new UiRect(0f, (Bounds.Height - height) * 0.5f, Bounds.Width, height);
                Color color = IsFocusVisible ? owner.DividerFocusColor : IsHovered || pointer.HasValue ? owner.DividerHoverColor : owner.DividerColor;
                UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(line), color);
            }

            protected override void OnHoverChanged(bool hovered) => InvalidateVisual();

            protected override void OnHiddenFromTree() => pointer = null;

            public override void OnUnreachable()
            {
                pointer = null;
                base.OnUnreachable();
            }
        }

        private sealed class Pane : UiPanelNode
        {
            public Pane() => Layout = UiLayoutSpec.Fill();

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
        }
    }
}
