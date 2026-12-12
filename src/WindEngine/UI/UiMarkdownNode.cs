using WindEngine.Fonts;
using WindEngine.Text.Unicode;

namespace WindEngine.UI;

/// <summary>Fonts and colors used by the engine's Markdown reader. Fonts and images remain owned by the caller.</summary>
public sealed record UiMarkdownStyle
{
    public Font Font { get; init; }
    public Font HeadingFont { get; init; }
    public Font StrongFont { get; init; }
    public Font EmphasisFont { get; init; }
    public Font CodeFont { get; init; }
    public Color TextColor { get; init; } = Color.White;
    public Color EmphasisColor { get; init; } = new(226, 210, 174);
    public Color LinkColor { get; init; } = new(112, 191, 255);
    public Color ActiveLinkColor { get; init; } = new(255, 228, 145);
    public Color CodeBackground { get; init; } = new(55, 59, 66);
    public Color SelectionColor { get; init; } = new(62, 111, 168, 200);
    public Color RuleColor { get; init; } = new(125, 132, 141);

    internal Font SelectFont(UiMarkdownDocument.Face face, int heading)
    {
        if ((face & UiMarkdownDocument.Face.Code) != 0) return CodeFont ?? Font;
        if (heading > 0 && HeadingFont != null) return HeadingFont;
        if ((heading > 0 || (face & UiMarkdownDocument.Face.Strong) != 0) && StrongFont != null) return StrongFont;
        if ((face & UiMarkdownDocument.Face.Emphasis) != 0 && EmphasisFont != null) return EmphasisFont;
        return Font;
    }
}

/// <summary>A read-only CommonMark view. Use inside a UiScrollViewNode for long documents.</summary>
public sealed partial class UiMarkdownNode : UiNode
{
    private string markdown = "";
    private UiMarkdownDocument document = new("");
    private UiMarkdownStyle style = new();
    private UiMarkdownLayout flow;
    private float flowWidth;
    private (int Body, int Heading, int Strong, int Emphasis, int Code, DictionaryLineBreaks Breaks) flowContext;
    private (int Body, int Heading, int Strong, int Emphasis, int Code, DictionaryLineBreaks Breaks) CurrentContext =>
        (style.Font?.MetricsVersion ?? 0, style.HeadingFont?.MetricsVersion ?? 0, style.StrongFont?.MetricsVersion ?? 0,
            style.EmphasisFont?.MetricsVersion ?? 0, style.CodeFont?.MetricsVersion ?? 0,
            style.Font?.DictionaryBreaks ?? Services?.Render.DictionaryBreaks ?? DictionaryLineBreaks.Standalone);
    private readonly List<LinkNode> links = [];
    private readonly Dictionary<string, Image> images = new(StringComparer.Ordinal);
    private Func<string, Image> resolveImage;

    public UiMarkdownNode()
    {
        Layout = new UiLayoutSpec { AnchorMax = new(1, 0), HorizontalAlignment = UiHorizontalAlignment.Stretch };
        Focusable = true;
        HitTestMode = UiHitTestMode.SelfAndChildren;
    }

    public string Markdown
    {
        get => markdown;
        set
        {
            value ??= "";
            if (value == markdown) return;
            var parsed = new UiMarkdownDocument(value);
            foreach (var link in links) RemoveChild(link);
            links.Clear();
            foreach (var (label, target) in parsed.Links) links.Add(Add(new LinkNode(this, label, target)));
            markdown = value;
            ResetSelection();
            document = parsed;
            RefreshImages();
            NotifyAccessibilityChanged();
        }
    }

    public UiMarkdownStyle Style
    {
        get => style;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (style == value) return;
            style = value;
            flow = null;
            InvalidateMeasure();
        }
    }

    public Font Font { get => Style.Font; set => Style = Style with { Font = value }; }

    /// <summary>Receives the Markdown destination, including relative paths and fragments. The application decides how to handle it.</summary>
    public Action<string> LinkActivated { get; set; }

    /// <summary>Supplies an engine image for a Markdown source. Unresolved images display their alternative text.</summary>
    public Func<string, Image> ResolveImage
    {
        get => resolveImage;
        set
        {
            if (resolveImage == value) return;
            resolveImage = value;
            RefreshImages();
        }
    }

    public void RefreshImages()
    {
        images.Clear();
        flow = null;
        InvalidateMeasure();
    }

    private Image FindImage(string source)
    {
        if (resolveImage == null) return null;
        if (!images.TryGetValue(source, out var image)) images[source] = image = resolveImage(source);
        return image;
    }

    private void Reflow(float width)
    {
        width = Math.Max(0, width);
        var context = CurrentContext;
        if (flow != null && flowWidth == width && flowContext == context) return;
        flow = new UiMarkdownLayout(document, style, width, FindImage, context.Breaks);
        visualRun = -1;
        flowWidth = width;
        flowContext = context;
        foreach (var link in links) link.ClearFragments();
        foreach (var run in flow.Runs)
            if (run.Link >= 0) links[run.Link].AddFragment(run.VisibleBounds);
    }

    protected internal override void CollectLayoutFonts(Action<Font> collect)
    {
        collect(style.Font);
        collect(style.HeadingFont);
        collect(style.StrongFont);
        collect(style.EmphasisFont);
        collect(style.CodeFont);
    }

    protected override UiSize MeasureSelf(UiSize availableSize)
    {
        bool fixedWidth = Layout.Width.HasValue || Layout.StretchesWidth;
        bool fixedHeight = Layout.Height.HasValue || Layout.StretchesHeight;
        UiSize slot = Layout.ResolveMeasureSize(availableSize);
        float widthLimit = fixedWidth ? slot.Width :
            UiLayoutSpec.ClampSize(availableSize.Width - Layout.Margin.Horizontal, Layout.MinWidth, Layout.MaxWidth);
        float width = Math.Min(widthLimit, float.MaxValue);
        Reflow(width);
        if (!fixedWidth)
        {
            width = UiLayoutSpec.ClampSize(flow.Size.Width, Layout.MinWidth, Layout.MaxWidth);
            Reflow(width);
        }

        float height = fixedHeight ? slot.Height : UiLayoutSpec.ClampSize(flow.Size.Height, Layout.MinHeight, Layout.MaxHeight);
        return new(width, height);
    }

    protected override void ArrangeChildren()
    {
        Reflow(Bounds.Width);
        foreach (var link in links) link.Arrange(link.Extent);
    }

    protected override void DrawSelf(Graphics g)
    {
        if (flow == null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        if (flowContext != CurrentContext) ArrangeChildren();
        using (var scope = g.Borrow())
        {
            Graphics clipped = scope.Graphics;
            clipped.ClipRect(GetAbsoluteBounds().ToFRect());
            foreach (var d in flow.Decorations)
                UiImageDrawing.FillRectMatrix(clipped, LocalToAbsolute(d.Bounds), d.Background ? style.CodeBackground : style.RuleColor);
            var viewportClip = clipped.ClippingRectangle;
            int paintLayers = 1;
            foreach (var run in flow.Runs)
                paintLayers = Math.Max(paintLayers, run.Prepared?.PaintLayerCount ?? 1);
            bool backgroundPass = paintLayers > 1 || SelectionLength > 0;
            if (backgroundPass)
                foreach (var run in flow.Runs)
                {
                    if ((run.Face & UiMarkdownDocument.Face.Code) == 0) continue;
                    SetRunClip(run);
                    UiImageDrawing.FillRectMatrix(clipped, LocalToAbsolute(run.Bounds), style.CodeBackground);
                }
            clipped.ClippingRectangle = viewportClip;
            DrawTextSelection(clipped);

            // A run with fewer layers joins the foreground pass alongside the other runs.
            for (int depth = paintLayers - 1; depth >= 0; depth--)
            for (int i = 0; i < flow.Runs.Count; i++)
            {
                var run = flow.Runs[i];
                int layer = (run.Prepared?.PaintLayerCount ?? 1) - 1 - depth;
                if (layer < 0) continue;
                SetRunClip(run);
                var rect = LocalToAbsolute(run.Bounds);
                if (!backgroundPass && (run.Face & UiMarkdownDocument.Face.Code) != 0)
                    UiImageDrawing.FillRectMatrix(clipped, rect, style.CodeBackground);
                if (run.Image != null)
                {
                    UiImageDrawing.DrawImage(clipped, run.Image, null, rect, Color.White);
                    DrawImageSelection(clipped, i, run);
                }
                else
                {
                    bool strong = (run.Face & UiMarkdownDocument.Face.Strong) != 0;
                    bool emphasis = (run.Face & UiMarkdownDocument.Face.Emphasis) != 0;
                    var color = emphasis && style.EmphasisFont == null ? style.EmphasisColor : style.TextColor;
                    if (run.Link >= 0) color = LinkColor(links[run.Link]);
                    var savedClip = clipped.ClippingRectangle;
                    if (run.ClipLeft || run.ClipRight)
                    {
                        double l = run.ClipLeft ? Math.Max(savedClip.X, rect.Left + clipped.TransX) : savedClip.X;
                        double r = run.ClipRight ? Math.Min(savedClip.X + savedClip.Width, rect.Right + clipped.TransX) : savedClip.X + savedClip.Width;
                        clipped.ClippingRectangle = new(l, savedClip.Y, Math.Max(0, r - l), savedClip.Height);
                    }
                    var baseline = new UiPoint(run.Bounds.X - run.ShapedOffset, run.Bounds.Y + run.Font.LayoutAscent * run.Scale);
                    DrawText(clipped, run.Prepared, color, baseline, run.Scale, run.Scale, layer);
                    if (strong && style.StrongFont == null && run.Font != style.HeadingFont)
                        DrawText(clipped, run.Prepared, color, new(baseline.X + 1, baseline.Y), run.Scale, run.Scale, layer);
                    clipped.ClippingRectangle = savedClip;
                }
                if (depth == 0 && run.Link >= 0)
                    UiImageDrawing.FillRectMatrix(clipped, LocalToAbsolute(new UiRect(run.Bounds.X, run.Bounds.Bottom - 1, run.Bounds.Width, 1)), LinkColor(links[run.Link]));
            }

            void SetRunClip(UiMarkdownLayout.Run run)
            {
                clipped.ClippingRectangle = viewportClip;
                if (run.CellClip is { } cell) clipped.ClipRect(LocalToAbsolute(cell).ToFRect());
            }
        }
    }

    private Color LinkColor(LinkNode link) => link.IsHovered || link.IsFocusVisible ? style.ActiveLinkColor : style.LinkColor;

    private sealed class LinkNode : HoverableUiNode
    {
        private readonly UiMarkdownNode owner;
        private readonly string target;
        private readonly List<UiRect> fragments = [];
        private (UiPointerKind, int)? pressed;
        internal UiRect Extent { get; private set; }

        internal LinkNode(UiMarkdownNode owner, string label, string target)
        {
            this.owner = owner;
            this.target = target;
            AccessibleName = label.Length == 0 ? target : label;
            AccessibleDescription = target;
            HitTestMode = UiHitTestMode.Self;
        }

        public override AccessibilityInfo GetAccessibilityInfo() => new(AccessibleName, AccessibilityRole.Link, Description: target);

        internal void ClearFragments()
        {
            fragments.Clear();
            Extent = UiRect.Empty;
            Focusable = false;
        }

        internal void AddFragment(UiRect rect)
        {
            if (rect.Width <= 0 || rect.Height <= 0) return;
            Focusable = true;
            if (fragments.Count == 0) Extent = rect;
            else
            {
                float x = Math.Min(rect.Left, Extent.Left), y = Math.Min(rect.Top, Extent.Top);
                Extent = new(x, y, Math.Max(Extent.Right, rect.Right) - x, Math.Max(Extent.Bottom, rect.Bottom) - y);
            }
            fragments.Add(rect);
        }

        protected override bool ContainsPoint(UiPoint point)
        {
            var local = owner.AbsoluteToLocal(point);
            foreach (var rect in fragments) if (rect.Contains(local)) return true;
            return false;
        }

        protected internal override bool OnPointerEvent(UiInputRouter router, UiPointerEvent e)
        {
            bool dragged = owner.TrackSelection(e);
            var id = (e.Kind, e.PointerId);
            if (e.Phase == UiPointerPhase.Cancel)
            {
                if (pressed == id) pressed = null;
                return true;
            }
            if (e.Button != UiPointerButton.Primary) return false;
            if (e.Phase == UiPointerPhase.Down) { pressed = id; return true; }
            if (e.Phase != UiPointerPhase.Up || pressed != id) return false;
            pressed = null;
            if (!dragged && ContainsPoint(e.Position) && owner.GetAbsoluteBounds().Contains(e.Position)) Activate(router);
            return true;
        }

        protected override bool OnActivate(UiInputRouter router)
        {
            if (Parent != owner || owner.LinkActivated == null) return false;
            owner.LinkActivated(target);
            return true;
        }

        public override void OnUnreachable()
        {
            pressed = null;
            base.OnUnreachable();
        }
    }
}
