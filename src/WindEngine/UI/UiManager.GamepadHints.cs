namespace WindEngine.UI
{
    public sealed partial class UiManager
    {
        private bool gamepadHintsVisible;
        private InputGamePadType gamepadHintType;
        private bool gamepadHintKeyboard;
        internal bool KeyboardGamepadHintsEnabled { get; set; }
        internal bool GamepadHintsUseKeyboard => this.gamepadHintKeyboard && KeyboardGamepadHintsEnabled;
        internal bool GamepadHintsVisible => (Services.Registry.GetBool("ui.showGamepadHints") ?? true) && this.gamepadHintsVisible && (!this.gamepadHintKeyboard || KeyboardGamepadHintsEnabled);

        private void DrawGamepadHints(Graphics g, UiRoot root)
        {
            if (!GamepadHintsVisible || root != GetFocusedRoot())
            {
                return;
            }

            UiNode scope = root == this.screenRoot ? GetFocusedScreenRegistration()?.RootNode : root.RootNode;
            scope = FindGamepadModalScope(scope) ?? scope;
            if (scope == null)
            {
                return;
            }

            for (UiNode node = root.InputRouter.FocusedNode; node != null && node != scope; node = node.Parent)
            {
                if (node.Navigation.IsFocusScope && node.Navigation.TrapFocus)
                {
                    scope = node;
                    break;
                }
            }

            Rect viewport = root.WidgetBounds;
            Services.Hints.DrawUi(g, scope, root.InputRouter, new UiRect(0, 0, viewport.Width, viewport.Height), this.gamepadHintType, GamepadHintsUseKeyboard);
        }
    }
}
