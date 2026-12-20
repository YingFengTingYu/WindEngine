using WindEngine.UI.Input;
using WindEngine.UI.Overlays;

namespace WindEngine.UI.Core;

public sealed partial class UiManager
{
    internal IReadOnlyList<UiRoot> AccessibilityRoots => this.roots;

    internal (UiRoot Root, UiNode Node) GetAccessibilityModal()
    {
        for (int index = this.roots.Count - 1; index >= 0; index--)
        {
            UiRoot root = this.roots[index];
            if (!this.focus.IsActiveRoot(root)) continue;
            UiNode modal = UiInputScope.FindModal(root.RootNode);
            if (modal != null) return (root, modal);
            if (root.RootNode is UiDialogNode) return (root, root.RootNode);
        }
        return default;
    }

    public (UiNode? Scope, UiNode? Focus) GetAccessibilityFocus()
    {
        var state = GetInputContext();
        return (state.ActiveScope, state.AccessibilityFocus);
    }
}
