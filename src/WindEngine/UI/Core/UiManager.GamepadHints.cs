using WindEngine.Graphics.Drawing;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.Input;

namespace WindEngine.UI.Core
{
    public sealed partial class UiManager
    {
        public bool KeyboardGamepadHintsEnabled { get; set; }
        public InputGamePadType GamepadHintType => this.gamepad.HintType;
        public bool GamepadHintsUseKeyboard => this.gamepad.HintKeyboard && KeyboardGamepadHintsEnabled;
        public bool GamepadHintsVisible => (Services.Registry.GetBool("ui.showGamepadHints") ?? true) && this.gamepad.HintsVisible && (!this.gamepad.HintKeyboard || KeyboardGamepadHintsEnabled);

        /// <summary>Draw host-specific hints using the same input source, glyphs and visibility as node hints.</summary>
        public void DrawGamepadHintStrip(DrawingContext graphics, IReadOnlyList<GamepadHint> hints, Rect area,
            IReadOnlyList<Rect>? occupied = null)
        {
            if (GamepadHintsVisible)
            {
                Services.Hints.DrawStrip(graphics, GamepadHintType, hints, area, GamepadHintsUseKeyboard, occupied);
            }
        }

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
