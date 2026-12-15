using WindEngine.UI.Controls;
using WindEngine.UI.Core;

namespace WindEngine.UI.Input;

internal sealed class UiRootFocus(IReadOnlyList<UiRoot> roots)
{
    private bool focusVisible;
    internal UiRoot Selected { get; private set; }
    internal event Action<UiRoot> Changed;

    internal bool IsRegistered(UiRoot root) => root != null && roots.Contains(root);
    internal bool IsActiveRoot(UiRoot root) => IsRegistered(root) && root.IsVisible && !root.IsDisabled;

    internal (UiNode Scope, UiNode Focus) Current()
    {
        var root = GetFocusedRoot();
        var router = root?.InputRouter;
        var node = router?.GetValidFocus();
        var scope = router?.ActiveScope;
        return (scope, root == Selected && node != null && scope?.ContainsNode(node) == true ? node : null);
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
