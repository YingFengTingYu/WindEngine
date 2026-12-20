using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;

namespace WindEngine.UI.Input
{
    /// <summary>Read-only snapshot. InputRoot can be a fallback awaiting selection on the next input.</summary>
    public readonly record struct UiInputContext(UiRoot? SelectedRoot, UiRoot? InputRoot, UiNode? Page,
        UiNode? ActiveScope, UiNode? FocusedNode, UiNode? Modal, bool IsComposing)
    {
        public UiNode? AccessibilityFocus => SelectedRoot == InputRoot ? FocusedNode : null;
        public UiTextInputNode? TextInput => AccessibilityFocus as UiTextInputNode;
    }

    /// <summary>A contact claimed by UiManager. LogicalPosition uses manager coordinates.
    /// RootPosition is the last delivered node-event position. A blocking hit can have no root.</summary>
    public readonly record struct UiTouchState(long TouchId, int PointerId, bool IsPrimary, UiRoot? Root,
        UiNode? CapturedNode, UiPoint LogicalPosition, UiPoint? RootPosition)
    {
        public bool IsBlocked => Root == null;
    }
}
