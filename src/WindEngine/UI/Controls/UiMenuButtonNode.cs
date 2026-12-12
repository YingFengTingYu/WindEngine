using WindEngine.UI.Input;

namespace WindEngine.UI.Controls;

internal class UiMenuButtonNode : UiButtonNode
{
    protected internal override bool OnPointerEvent(UiInputRouter router, UiPointerEvent e) =>
        !(e.Phase is UiPointerPhase.Down or UiPointerPhase.Up && e.Button != UiPointerButton.Primary) && base.OnPointerEvent(router, e);
}
