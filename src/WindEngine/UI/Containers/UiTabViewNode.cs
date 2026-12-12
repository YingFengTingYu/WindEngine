using WindEngine.Graphics.Drawing;
using WindEngine.Fonts;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Containers;

public sealed class UiTabViewNode : UiPanelNode
{
    private sealed class TabButton(UiNode page) : UiMenuButtonNode
    {
        internal UiNode Page { get; } = page;
        internal UiNode LastFocus { get; set; }
        protected override void DrawSelf(DrawingContext g)
        {
            base.DrawSelf(g);
            if (Page.Visible)
                UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(new UiRect(0, Math.Max(0, Bounds.Height - 2), Bounds.Width, 2)), FocusColor);
        }
        public override AccessibilityInfo GetAccessibilityInfo() => AccessibilityInfoProvider?.Invoke() ??
            new(string.IsNullOrEmpty(AccessibleName) ? Text : AccessibleName, AccessibilityRole.Toggle, Checked: Page.Visible);
    }

    private readonly UiStackPanelNode strip;
    private readonly List<TabButton> tabs = [];
    private UiInputRouter lastRouter;
    private int selected = -1;
    private Font font;
    public UiTabViewNode()
    {
        Layout = UiLayoutSpec.Fill();
        strip = Add(new UiStackPanelNode { Layout = new UiLayoutSpec(), Orientation = UiOrientation.Horizontal });
    }
    public Font Font
    {
        get => font;
        set { font = value; foreach (var tab in tabs) tab.Font = value; InvalidateMeasure(); }
    }
    public int SelectedIndex => selected;
    public UiNode SelectedPage => selected >= 0 ? tabs[selected].Page : null;
    public event Action<UiTabViewNode, int> SelectionChanged;

    public UiButtonNode AddTab(string title, UiNode page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.Parent != null || page.ContainsNode(this)) throw new ArgumentException("Supply a detached page.", nameof(page));
        var tab = strip.Add(new TabButton(page) { Text = title, Font = Font, Layout = new UiLayoutSpec { MinWidth = 48, MinHeight = 28 } });
        tabs.Add(tab);
        page.Visible = false;
        AddChild(page);
        tab.Activated = action => SelectTab(tabs.IndexOf(tab), action.InputRouter);
        if (selected < 0) SelectTab(0);
        return tab;
    }

    public void SelectTab(int index, UiInputRouter router = null)
    {
        if ((uint)index >= (uint)tabs.Count) throw new ArgumentOutOfRangeException(nameof(index));
        if (selected == index) return;
        router ??= lastRouter;
        bool moveFocus = router != null && ContainsNode(router.FocusedNode);
        if (selected >= 0)
        {
            tabs[selected].Page.Visible = false;
            tabs[selected].NotifyAccessibilityChanged();
        }
        selected = index;
        var tab = tabs[index];
        tab.Page.Visible = true;
        tab.NotifyAccessibilityChanged();
        if (moveFocus)
        {
            if (tab.Page.ContainsNode(tab.LastFocus) && router.CanFocus(tab.LastFocus)) router.SetFocus(tab.LastFocus, false);
            else if (!router.FocusDefault(tab.Page)) router.SetFocus(tab);
        }
        InvalidateMeasure();
        SelectionChanged?.Invoke(this, index);
    }

    protected override void OnFocusWithin(UiInputRouter router, UiNode node)
    {
        lastRouter = router;
        if (SelectedPage?.ContainsNode(node) == true) tabs[selected].LastFocus = node;
    }

    protected internal override bool OnCommand(UiInputRouter router, UiCommand command)
    {
        if (tabs.Count == 0) return base.OnCommand(router, command);
        bool onStrip = strip.ContainsNode(router.FocusedNode);
        int delta = command switch
        {
            UiCommand.NextTab => 1, UiCommand.PreviousTab => -1,
            UiCommand.MoveRight when onStrip => 1, UiCommand.MoveLeft when onStrip => -1, _ => 0
        };
        if (delta == 0) return base.OnCommand(router, command);
        var index = (selected + delta + tabs.Count) % tabs.Count;
        SelectTab(index, router);
        if (onStrip && selected == index) router.SetFocus(tabs[index]);
        return true;
    }

    protected override void ArrangeChildren()
    {
        float header = Math.Min(Bounds.Height, strip.DesiredSize.Height);
        strip.Arrange(new(0, 0, Bounds.Width, header));
        SelectedPage?.Arrange(new(0, header, Bounds.Width, Bounds.Height - header));
    }
    public override void OnUnreachable() { lastRouter = null; base.OnUnreachable(); }
}
