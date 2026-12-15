using WindEngine.UI.Core;
using WindEngine.UI.Overlays;

namespace WindEngine.UI.Input;

internal static class UiInputScope
{
    internal static UiNode Resolve(UiNode page, UiNode focused)
        => Resolve(page, focused, out _);

    internal static UiNode Resolve(UiNode page, UiNode focused, out UiNode modal)
    {
        modal = FindModal(page);
        UiNode scope = modal ?? page;
        if (scope is not { Visible: true, Enabled: true }) return null;
        if (focused == null || !scope.ContainsNode(focused)) return scope;

        for (var node = focused; node != scope; node = node.Parent)
        {
            if (node.Navigation.IsFocusScope && node.Navigation.TrapFocus) return node;
        }

        return scope;
    }

    internal static bool IsReachable(UiNode scope, UiNode node)
    {
        for (; node != null; node = node.Parent)
        {
            if (!node.Visible || !node.Enabled) return false;
            if (node == scope) return true;
        }

        return false;
    }

    internal static UiNode FindModal(UiNode node)
    {
        if (node == null || !node.Visible || !node.Enabled)
        {
            return null;
        }

        if (node is UiModalLayerNode { TopModal: { } modal })
        {
            return FindModal(modal) ?? modal;
        }

        for (int i = node.Children.Count - 1; i >= 0; i--)
        {
            UiNode modalScope = FindModal(node.Children[i]);
            if (modalScope != null)
            {
                return modalScope;
            }
        }

        return null;
    }
}
