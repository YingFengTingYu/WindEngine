using WindEngine.UI.Core;

namespace WindEngine.UI.Input
{
    public sealed class UiNavigation
    {
        public int TabIndex { get; set; }
        public bool IsTabStop { get; set; } = true;
        public UiNavigationGroup? Group { get; set; }
        public UiNode? Left { get; set; }
        public UiNode? Right { get; set; }
        public UiNode? Up { get; set; }
        public UiNode? Down { get; set; }
        public UiNode? DefaultFocus { get; set; }
        public bool IsFocusScope { get; set; }
        public bool TrapFocus { get; set; }
    }
}
