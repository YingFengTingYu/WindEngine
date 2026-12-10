using System.Runtime.CompilerServices;
using WindEngine.UI;

namespace WindEngine;

[Flags]
internal enum AccessibilityAction
{
    None = 0,
    Focus = 1,
    Invoke = 2,
    Toggle = 4,
    SetRangeValue = 8,
    SetText = 16,
    ScrollIntoView = 32
}

internal enum AccessibilityActionResult { Applied, Unavailable, Disabled, Unsupported, InvalidArgument }

internal readonly record struct AccessibilityRange(double Value, double Minimum, double Maximum, double Step, bool ReadOnly);

internal sealed record AccessibilityNode(
    int Id, int Parent, int[] Children, AccessibilityInfo Info, Rect Bounds, Rect VisibleBounds,
    bool Enabled, bool Focusable, AccessibilityAction Actions, AccessibilityRange? Range, int Caret = -1);

internal sealed record AccessibilityTree(IReadOnlyDictionary<int, AccessibilityNode> Nodes, int Focus)
{
    internal const int RootId = 1;

    internal static AccessibilityNode CreateRoot(Rect client, Rect visibleBounds, int[] children) =>
        new(RootId, 0, children, default, client, visibleBounds, true, true, AccessibilityAction.Focus, null);

    internal int HitTest(double x, double y)
    {
        return Find(Nodes[RootId]);

        int Find(AccessibilityNode node)
        {
            for (int index = node.Children.Length - 1; index >= 0; index--)
            {
                int child = Find(Nodes[node.Children[index]]);
                if (child != 0) return child;
            }
            Rect bounds = node.VisibleBounds;
            return x >= bounds.X && x < (double)bounds.X + bounds.Width &&
                y >= bounds.Y && y < (double)bounds.Y + bounds.Height ? node.Id : 0;
        }
    }
}

/// <summary>Projects the UI and resolves actions on the application thread.</summary>
internal sealed class UiAccessibilityTree
{
    private sealed record Identity(int Id, (int Version, int Index)? Row);
    private sealed record Target(UiRoot Root, UiNode Node, (int Version, int Index)? Row);

    private readonly ConditionalWeakTable<UiNode, Identity> identities = new();
    private Dictionary<int, Target> targets = new();
    private int nextId = AccessibilityTree.RootId;

    internal AccessibilityTree Capture(UiManager ui, Rect client, bool visible, bool focused)
    {
        Dictionary<int, AccessibilityNode> nodes = new();
        Dictionary<int, Target> nextTargets = new();
        List<int> children = new();
        UiNode inputFocus = focused ? ui.GetAccessibilityInputFocus() : null;
        int focus = focused ? AccessibilityTree.RootId : 0;
        Rect clip = visible ? client : default;
        if (visible && ui.Services.ScreenScales.ClipsToContent)
        {
            FRect content = ui.Services.ScreenScales.ContentPixels;
            clip = clip.Intersection(ScreenScales.EnclosingPixels(content.X + client.X, content.Y + client.Y,
                content.X + content.Width + client.X, content.Y + content.Height + client.Y, null));
        }
        var (modalRoot, modal) = ui.GetAccessibilityModal();
        if (modal != null)
        {
            Visit(modalRoot, modal, AccessibilityTree.RootId, children, true, clip, null);
        }
        else
        {
            foreach (UiRoot root in ui.AccessibilityRoots)
            {
                if (root.IsVisible) Visit(root, root.RootNode, AccessibilityTree.RootId, children, !root.IsDisabled, clip, null);
            }
        }
        nodes.Add(AccessibilityTree.RootId, AccessibilityTree.CreateRoot(client, clip, children.ToArray()));
        targets = nextTargets;
        return new(nodes, focus);

        void Visit(UiRoot root, UiNode node, int parent, List<int> siblings, bool enabled, Rect visibleClip, UiScrollViewNode scroll)
        {
            if (!node.Visible) return;
            enabled &= node.Enabled;
            AccessibilityInfo info = node.GetAccessibilityInfo();
            if (node is UiLabelNode label) info = info with { Role = AccessibilityRole.Text,
                Name = string.IsNullOrWhiteSpace(info.Name) ? label.Text : info.Name };
            if (node is UiHyperlinkNode) info = info with { Role = AccessibilityRole.Link };
            if (node is UiTextInputNode { PasswordChar: not '\0' } || info.Password)
                info = info with { Password = true, Value = null, Details = null };

            int childParent = parent;
            List<int> childSiblings = siblings;
            Rect bounds = GetBounds(node, ui.Services.ScreenScales, client);
            if (info.Role != AccessibilityRole.None || !string.IsNullOrWhiteSpace(info.Name)
                || !string.IsNullOrWhiteSpace(info.Description) || node.Focusable || node.Activated != null)
            {
                if (info.Role == AccessibilityRole.None && node.Activated != null) info = info with { Role = AccessibilityRole.Button };
                var row = (node.Parent as UiVirtualListNode)?.GetAccessibilityRow(node);
                if (!identities.TryGetValue(node, out Identity identity) || identity.Row != row)
                {
                    identity = new(++nextId, row);
                    identities.AddOrUpdate(node, identity);
                }
                childParent = identity.Id;
                childSiblings = new();
                siblings.Add(identity.Id);
                AccessibilityRange? range = node switch
                {
                    UiSliderNode slider => new(slider.Value, slider.Minimum, slider.Maximum, slider.Step, false),
                    UiProgressBarNode { IsIndeterminate: false } progress => new(progress.Value, progress.Minimum, progress.Maximum, 0, true),
                    _ => null
                };
                AccessibilityAction actions = node.Focusable ? AccessibilityAction.Focus : AccessibilityAction.None;
                if (node is UiToggleNode) actions |= AccessibilityAction.Toggle;
                else if (CanInvoke(node, info.Role)) actions |= AccessibilityAction.Invoke;
                if (node is UiSliderNode) actions |= AccessibilityAction.SetRangeValue;
                if (node is UiTextInputNode && !info.Password) actions |= AccessibilityAction.SetText;
                if (scroll != null) actions |= AccessibilityAction.ScrollIntoView;
                if (inputFocus == node) focus = identity.Id;
                nextTargets.Add(identity.Id, new(root, node, row));
                foreach (UiNode child in node.Children)
                    Visit(root, child, childParent, childSiblings, enabled,
                        node is UiScrollViewNode ? visibleClip.Intersection(bounds) : visibleClip,
                        node as UiScrollViewNode ?? scroll);
                nodes.Add(identity.Id, new(identity.Id, parent, childSiblings.ToArray(), info, bounds,
                    visibleClip.Intersection(bounds), enabled, node.Focusable, actions, range,
                    node is UiTextInputNode editor && !info.Password ? editor.CursorIndex : -1));
                return;
            }

            if (node is UiScrollViewNode scrollView)
            {
                scroll = scrollView;
                visibleClip = visibleClip.Intersection(bounds);
            }
            foreach (UiNode child in node.Children)
                Visit(root, child, childParent, childSiblings, enabled, visibleClip, scroll);
        }
    }

    internal AccessibilityActionResult Perform(UiManager ui, int id, AccessibilityAction action, double number, string text)
    {
        if (id == AccessibilityTree.RootId && action == AccessibilityAction.Focus)
        {
            ui.RestoreFocus();
            return AccessibilityActionResult.Applied;
        }
        if (!targets.TryGetValue(id, out Target target)) return AccessibilityActionResult.Unavailable;
        var (root, node, row) = target;
        if (!ui.AccessibilityRoots.Contains(root) || !root.IsVisible || !root.RootNode.ContainsNode(node) ||
            row != (node.Parent as UiVirtualListNode)?.GetAccessibilityRow(node))
            return AccessibilityActionResult.Unavailable;

        var (_, modal) = ui.GetAccessibilityModal();
        if (modal != null && !modal.ContainsNode(node)) return AccessibilityActionResult.Unavailable;
        if (root.IsDisabled) return AccessibilityActionResult.Disabled;
        for (UiNode ancestor = node; ancestor != null; ancestor = ancestor.Parent)
        {
            if (!ancestor.Visible) return AccessibilityActionResult.Unavailable;
            if (!ancestor.Enabled) return AccessibilityActionResult.Disabled;
        }

        UiInputRouter router = root.InputRouter;
        switch (action)
        {
            case AccessibilityAction.Focus when router.CanFocus(node):
                ui.SetFocusedRoot(root);
                router.SetFocusVisible(true);
                router.SetFocus(node);
                return AccessibilityActionResult.Applied;
            case AccessibilityAction.Invoke when CanInvoke(node, node.GetAccessibilityInfo().Role):
            case AccessibilityAction.Toggle when node is UiToggleNode:
                return node.PressAndActivate(router) ? AccessibilityActionResult.Applied : AccessibilityActionResult.Unsupported;
            case AccessibilityAction.SetRangeValue when node is UiSliderNode slider:
                if (!double.IsFinite(number) || number < slider.Minimum || number > slider.Maximum)
                    return AccessibilityActionResult.InvalidArgument;
                slider.SetValue(number);
                return AccessibilityActionResult.Applied;
            case AccessibilityAction.SetText when node is UiTextInputNode { PasswordChar: '\0' } input && !input.GetAccessibilityInfo().Password:
                input.SetText(text, true);
                return AccessibilityActionResult.Applied;
            case AccessibilityAction.ScrollIntoView:
                for (UiNode ancestor = node.Parent; ancestor != null; ancestor = ancestor.Parent)
                    if (ancestor is UiScrollViewNode scroll) scroll.BringIntoView(node);
                return AccessibilityActionResult.Applied;
            default:
                return AccessibilityActionResult.Unsupported;
        }
    }

    internal void Clear() => targets.Clear();

    private static bool CanInvoke(UiNode node, AccessibilityRole role) =>
        node is UiButtonNode or UiHyperlinkNode || node.Activated != null || role is AccessibilityRole.Button or AccessibilityRole.Link;

    private static Rect GetBounds(UiNode node, ScreenScales scale, Rect client)
    {
        UiRect bounds = node.GetAbsoluteBounds();
        UiPoint origin = node.WidgetDrawingOrigin;
        Rect result = ScreenScales.EnclosingPixels(bounds.Left + origin.X, bounds.Top + origin.Y,
            bounds.Right + origin.X, bounds.Bottom + origin.Y, scale);
        return new(client.X + result.X, client.Y + result.Y, result.Width, result.Height);
    }
}
