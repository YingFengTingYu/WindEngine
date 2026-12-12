using WindEngine.Graphics.Drawing;
using WindEngine.UI.Geometry;

namespace WindEngine.UI.Core
{
    public sealed partial class UiManager
    {
        internal bool KeyboardGamepadHintsEnabled { get; set; }
        internal bool GamepadHintsUseKeyboard => this.gamepad.HintKeyboard && KeyboardGamepadHintsEnabled;
        internal bool GamepadHintsVisible => (Services.Registry.GetBool("ui.showGamepadHints") ?? true) && this.gamepad.HintsVisible && (!this.gamepad.HintKeyboard || KeyboardGamepadHintsEnabled);

        private void DrawGamepadHints(DrawingContext g, UiRoot root)
        {
            if (!GamepadHintsVisible || root != this.focus.GetFocusedRoot())
            {
                return;
            }

            var scope = root.InputRouter.ActiveScope;
            if (scope == null) return;

            Rect viewport = root.WidgetBounds;
            Services.Hints.DrawUi(g, scope, root.InputRouter, new UiRect(0, 0, viewport.Width, viewport.Height), this.gamepad.HintType, GamepadHintsUseKeyboard);
        }
    }
}
