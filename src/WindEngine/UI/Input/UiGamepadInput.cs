using WindEngine.Input;
using WindEngine.UI.Core;
using WindEngine.UI.Scrolling;

namespace WindEngine.UI.Input
{
    internal sealed class UiGamepadInput
    {
        private readonly GamepadNavigationInput input = new();
        private readonly GamepadNavigationInput scrollInput = new();
        internal bool IsRepeat => this.input.IsRepeat;
        internal bool IsScrollRepeat => this.scrollInput.IsRepeat;

        public void Reset()
        {
            this.input.Reset();
            this.scrollInput.Reset();
        }

        internal UiCommand? UpdateScrollCommand(InputGamePadState state, double timeSeconds, UiScrollViewNode scrollTarget)
        {
            // 复用导航的死区、连发和切换上下文后回中规则，仅使用右摇杆纵轴。
            InputGamePadState scrollState = new(state.DeviceId, InputGamePadButtons.None, new InputPoint(0f, state.RightStick.Y))
            {
                IsConnected = state.IsConnected
            };
            GamepadCommand? command = this.scrollInput.Update(scrollState, timeSeconds, this.input.IsReady ? scrollTarget : null);
            return command switch
            {
                GamepadCommand.MoveUp => UiCommand.PageUp,
                GamepadCommand.MoveDown => UiCommand.PageDown,
                _ => null
            };
        }

        public UiCommand? Update(InputGamePadState state, double timeSeconds, object inputContext)
        {
            return ToUiCommand(UpdateCommand(state, timeSeconds, inputContext));
        }

        internal bool IsReady => this.input.IsReady;

        internal GamepadCommand? UpdateCommand(InputGamePadState state, double timeSeconds, object inputContext, bool continuousAnalog = false)
        {
            return this.input.Update(state, timeSeconds, inputContext, preciseAnalogNeutral: continuousAnalog, continuousAnalog: continuousAnalog);
        }

        internal static UiCommand? ToUiCommand(GamepadCommand? command)
        {
            return command switch
            {
                GamepadCommand.Activate or GamepadCommand.Start => UiCommand.Activate,
                GamepadCommand.Back or GamepadCommand.Pause => UiCommand.Back,
                GamepadCommand.SecondaryAction => UiCommand.ContextMenu,
                GamepadCommand.MoveLeft => UiCommand.MoveLeft,
                GamepadCommand.MoveRight => UiCommand.MoveRight,
                GamepadCommand.MoveUp => UiCommand.MoveUp,
                GamepadCommand.MoveDown => UiCommand.MoveDown,
                GamepadCommand.MovePrevious => UiCommand.MovePrevious,
                GamepadCommand.MoveNext => UiCommand.MoveNext,
                GamepadCommand.PageUp => UiCommand.PageUp,
                GamepadCommand.PageDown => UiCommand.PageDown,
                _ => null
            };
        }

        internal static bool RoutePagingCommand(UiNode page, UiInputRouter router, GamepadCommand command)
        {
            UiCommand? pageCommand = command switch
            {
                GamepadCommand.MovePrevious or GamepadCommand.PageUp => UiCommand.PageUp,
                GamepadCommand.MoveNext or GamepadCommand.PageDown => UiCommand.PageDown,
                _ => null
            };
            return pageCommand.HasValue && page.RouteCommand(router, pageCommand.Value);
        }
    }
}
