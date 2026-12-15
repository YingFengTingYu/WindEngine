using WindEngine.Display;
using System.Runtime.CompilerServices;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Input;
using WindEngine.UI.Scrolling;

namespace WindEngine.UI.Accessibility;

/// <summary>Projects the UI and resolves actions on the application thread.</summary>
internal sealed class UiAccessibilityTree
{
    private sealed record Identity(int Id, int Revision);
    private sealed record Target(UiRoot Root, UiNode Node, int Revision);

    private readonly ConditionalWeakTable<UiNode, Identity> identities = new();
    private Dictionary<int, Target> targets = new();
    private int nextId = AccessibilityTree.RootId;

    internal AccessibilityTree Capture(UiManager ui, Rect client, bool visible, bool focused)
    {
        Dictionary<int, AccessibilityNode> nodes = new();
        Dictionary<int, Target> nextTargets = new();
        List<int> children = new();
        UiNode inputFocus = focused ? ui.GetAccessibilityFocus().Focus : null;
        int focus = focused ? AccessibilityTree.RootId : 0;
        Rect clip = visible ? client : default;
        if (visible && ui.Services.Viewport.HasBars)
        {
            FRect content = ui.Services.Viewport.ContentPixels;
            content.Offset(client.X, client.Y);
            clip = clip.Intersection(ViewportTransform.Identity.LogicalToPixelBounds(content));
        }
        var (modalRoot, modal) = ui.GetAccessibilityModal();
        if (modal != null)
        {
            Visit(modalRoot, modal, AccessibilityTree.RootId, children, true, clip, null);
        }
        else
        {
            foreach (UiRoot root in ui.AccessibilityRoots.ToArray())
            {
                if (root.IsVisible && ui.AccessibilityRoots.Contains(root)) Visit(root, root.RootNode, AccessibilityTree.RootId, children, !root.IsDisabled, clip, null);
            }
        }
        nodes.Add(AccessibilityTree.RootId, AccessibilityTree.CreateRoot(client, clip, children.ToArray()));
        targets = nextTargets;
        return new(nodes, focus);

        void Visit(UiRoot root, UiNode node, int parent, List<int> siblings, bool enabled, Rect visibleClip, UiScrollViewNode scroll)
        {
            if (!node.Visible || !root.RootNode.ContainsNode(node)) return;
            int revision = node.InteractionRevision;
            enabled &= node.Enabled;
            AccessibilityInfo info = node.GetAccessibilityInfo();
            if (node.InteractionRevision != revision || !ui.AccessibilityRoots.Contains(root)) return;
            if (node is UiLabelNode label) info = info with { Role = AccessibilityRole.Text,
                Name = string.IsNullOrWhiteSpace(info.Name) ? label.Text : info.Name };
            if (node is UiHyperlinkNode) info = info with { Role = AccessibilityRole.Link };
            if (node is UiTextInputNode { PasswordChar: not '\0' } || info.Password)
                info = info with { Password = true, Value = null, Details = null };

            int childParent = parent;
            List<int> childSiblings = siblings;
            Rect bounds = GetBounds(node, client);
            if (info.Role != AccessibilityRole.None || !string.IsNullOrWhiteSpace(info.Name)
                || !string.IsNullOrWhiteSpace(info.Description) || node.Focusable || node.Activated != null)
            {
                if (info.Role == AccessibilityRole.None && node.Activated != null) info = info with { Role = AccessibilityRole.Button };
                if (!identities.TryGetValue(node, out Identity identity) || identity.Revision != revision)
                {
                    identity = new(++nextId, revision);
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
                if (node is UiTextInputNode { IsReadOnly: false } && !info.Password) actions |= AccessibilityAction.SetText;
                if (scroll != null) actions |= AccessibilityAction.ScrollIntoView;
                if (inputFocus == node) focus = identity.Id;
                nextTargets.Add(identity.Id, new(root, node, revision));
                foreach (UiNode child in node.Tree.PaintOrder)
                    Visit(root, child, childParent, childSiblings, enabled,
                        node.ClipsDescendants ? visibleClip.Intersection(bounds) : visibleClip,
                        node as UiScrollViewNode ?? scroll);
                nodes.Add(identity.Id, new(identity.Id, parent, childSiblings.ToArray(), info, bounds,
                    visibleClip.Intersection(bounds), enabled, node.Focusable, actions, range,
                    node is UiTextInputNode editor && !info.Password ? editor.CursorIndex : -1));
                return;
            }

            if (node is UiScrollViewNode scrollView) scroll = scrollView;
            if (node.ClipsDescendants) visibleClip = visibleClip.Intersection(bounds);
            foreach (UiNode child in node.Tree.PaintOrder)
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
        var (root, node, revision) = target;
        if (!ui.AccessibilityRoots.Contains(root) || !root.IsVisible || !root.RootNode.ContainsNode(node) ||
            revision != node.InteractionRevision)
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
            case AccessibilityAction.SetText when node is UiTextInputNode { IsReadOnly: false, PasswordChar: '\0' } input && !input.GetAccessibilityInfo().Password:
                return input.ReplaceAll(text) ? AccessibilityActionResult.Applied : AccessibilityActionResult.InvalidArgument;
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

    private static Rect GetBounds(UiNode node, Rect client)
    {
        Rect result = node.LocalToScreenPixels(new(0, 0, node.Bounds.Width, node.Bounds.Height));
        return new(client.X + result.X, client.Y + result.Y, result.Width, result.Height);
    }
}
