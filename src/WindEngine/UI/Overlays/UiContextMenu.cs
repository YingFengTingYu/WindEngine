using WindEngine.Graphics.Drawing;
using WindEngine.Fonts;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;
using WindEngine.UI.Scrolling;

namespace WindEngine.UI.Overlays;

public sealed class UiToolTipNode : UiLabelNode
{
    public UiToolTipNode()
    {
        Layout = new UiLayoutSpec { MaxWidth = 280 };
        Padding = new UiThickness(8, 5);
        Wrapping = UiTextWrapping.Wrap;
        HitTestMode = UiHitTestMode.None;
    }
    public Color Background { get; set; } = new(32, 38, 48);
    protected override void DrawSelf(DrawingContext g)
    {
        UiImageDrawing.FillRectMatrix(g, GetAbsoluteBounds(), Background);
        base.DrawSelf(g);
    }
}

public sealed class UiContextMenu
{
    private sealed record Entry(string Label, Action<UiActionContext> Execute, Func<bool> Enabled);
    private readonly List<Entry> entries = [];
    public Font Font { get; set; }
    public UiPopupLayerNode PopupLayer { get; set; }
    public void AddItem(string label, Action<UiActionContext> execute, Func<bool> enabled = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        entries.Add(new(label ?? "", execute, enabled));
    }
    public bool Open(UiInputRouter router, UiNode owner, UiPoint? screenPoint = null)
    {
        if (entries.Count == 0) return false;
        var layer = PopupLayer ?? UiPopupLayerNode.Find(router, owner);
        if (layer == null) return false;
        var menu = new UiScrollViewNode { FillColor = new(32, 38, 48), BounceEnabled = false };
        var stack = menu.Add(new UiStackPanelNode
        {
            Layout = new UiLayoutSpec { AnchorMax = new(1,0) }, Orientation = UiOrientation.Vertical,
            HorizontalContentAlignment = UiHorizontalAlignment.Stretch
        });
        float widest = 0;
        foreach (var entry in entries)
        {
            var row = stack.Add(new UiMenuButtonNode { Text = entry.Label, Font = Font, Enabled = entry.Enabled?.Invoke() ?? true,
                Layout = new UiLayoutSpec { Height = 32 } });
            widest = Math.Max(widest, row.MeasureTextWidth());
            row.Activated = _ =>
            {
                layer.Close();
                if (entry.Enabled?.Invoke() != false) entry.Execute(new UiActionContext(router, owner));
            };
        }
        // An all-disabled menu still needs a keyboard target for Escape.
        menu.Focusable = true;
        menu.Navigation.DefaultFocus = stack.Children.FirstOrDefault(x => x.Enabled) ?? menu;
        layer.Close();
        if (router.CanFocus(owner)) router.SetFocus(owner, false);
        layer.Show(router, owner, menu, new(Math.Max(100, widest + 24), 32 * Math.Min(10, entries.Count)), screenPoint);
        return true;
    }
}
