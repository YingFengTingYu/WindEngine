using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Overlays;

namespace WindEngine.UI.Input;

internal sealed class UiRootFocus(IReadOnlyList<UiRoot> roots)
{
    private bool focusVisible;
    internal UiRoot Selected { get; private set; }
    internal event Action<UiRoot> Changed;

    internal bool IsRegistered(UiRoot root) => root != null && roots.Contains(root);
    internal bool IsActiveRoot(UiRoot root) => IsRegistered(root) && root.IsVisible && !root.IsDisabled;

    internal UiRoot InputRoot => IsActiveRoot(Selected) ? Selected : GetFallbackFocusedRoot();

    internal UiInputContext Snapshot()
    {
        var root = InputRoot;
        var router = root?.InputRouter;
        var page = router?.Page;
        var node = router?.FocusedNode;
        if (node != null && (!node.IsFocused || !router.CanFocus(node))) node = null;
        var scope = UiInputScope.Resolve(page, node, out var modal);
        if (scope == null || !scope.ContainsNode(node)) node = null;
        return new(Selected, root, page, scope, node, modal ?? page as UiDialogNode,
            root == Selected && node is UiTextInputNode { IsComposing: true });
    }

    internal void Restore()
    {
        var root = GetFocusedRoot();
        EnsureFocus(root, root?.InputRouter.ActiveScope);
    }

    internal static void EnsureFocus(UiRoot root, UiNode scope)
    {
        if (scope == null) return;
        var router = root.InputRouter;
        // Keep the previous control when a temporary dialog gives up focus.
        if (router.GetValidFocus() is { } node && scope.ContainsNode(node)) return;
        router.SetFocus(null);
        router.FocusDefault(scope);
    }

    internal UiRoot GetFocusedRoot()
    {
        if (!IsActiveRoot(Selected)) Select(GetFallbackFocusedRoot());
        return Selected;
    }

    private UiRoot GetFallbackFocusedRoot()
    {
        for (int i = roots.Count - 1; i >= 0; i--)
        {
            if (i >= roots.Count) continue;
            var root = roots[i];
            if (root.IsVisible && !root.IsDisabled && root.InputRouter.Page != null && IsRegistered(root)) return root;
        }
        return null;
    }

    internal void Detach(UiRoot root)
    {
        root.InputRouter.SetFocusVisible(false);
        if (root == Selected) Select(GetFallbackFocusedRoot());
    }

    internal void Select(UiRoot root, UiNode pointerTarget = null)
    {
        if (Selected != root)
        {
            Selected?.CancelKeyRepeat();
            Selected = root;
            // Restoring a dialog may resume its editor. A pointer entering a different root
            // must not start that editor's native session before dispatching a hit elsewhere.
            if (pointerTarget != null && root?.InputRouter.FocusedNode is UiTextInputNode editor && pointerTarget != editor)
            {
                root.InputRouter.SetFocus(null);
                if (Selected != root) return;
            }
            Changed?.Invoke(root);
        }
        UpdateFocusVisibility();
    }

    internal void SetFocusVisible(bool visible)
    {
        focusVisible = visible;
        UpdateFocusVisibility();
    }

    private void UpdateFocusVisibility()
    {
        for (int i = 0; i < roots.Count; i++)
        {
            var root = roots[i];
            root.InputRouter.SetFocusVisible(focusVisible && root == Selected);
        }
    }
}
