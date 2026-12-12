using WindEngine.Input;
using WindEngine.UI.Core;

namespace WindEngine.UI.Controls
{
    public class HoverableUiNode : UiNode
    {
        protected virtual MouseCursorType HoverCursorType => MouseCursorType.Link;

        protected override void OnHoverChanged(bool hovered)
        {
            base.OnHoverChanged(hovered);
            Services?.Cursor.SwitchIfHovered(HoverCursorType, hovered);
        }

        public override void OnUnreachable()
        {
            base.OnUnreachable();
            SetHovered(false);
        }
    }
}
