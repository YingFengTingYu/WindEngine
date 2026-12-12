using WindEngine.Input;
using WindEngine.UI.Core;
using WindEngine.UI.Scrolling;

namespace WindEngine.UI.Input;

internal sealed class UiGamepadNavigator(UiRootFocus focus)
{
    private readonly UiGamepadInput gamepadInput = new();
    internal bool HintsVisible { get; private set; }
    internal InputGamePadType HintType { get; private set; }
    internal bool HintKeyboard { get; private set; }

    internal bool IsGamepadInputActive { get; private set; }

    internal void RememberGamepadInput(InputGamePadState state)
    {
        focus.Selected?.CancelKeyRepeat();
        IsGamepadInputActive = true;
        HintType = state.DisplayType;
        HintKeyboard = state.IsKeyboard;
    }

    internal void ForgetGamepadInput()
    {
        IsGamepadInputActive = false;
        ResetGamepadInput();
    }

    internal void ResetGamepadInput()
    {
        HintsVisible = false;
        gamepadInput.Reset();
        IsNavigationRepeat = false;
    }

    internal bool IsNavigationRepeat { get; private set; }

    internal void RefreshGamepadFocus()
    {
        if (!IsGamepadInputActive) return;
        var root = focus.GetFocusedRoot();
        RefreshGamepadFocus(root, root?.InputRouter.ActiveScope);
    }

    private void RefreshGamepadFocus(UiRoot root, UiNode scope)
    {
        if (!IsGamepadInputActive || scope == null) return;
        UiRootFocus.EnsureFocus(root, scope);
        HintsVisible = true;
        focus.SetFocusVisible(true);
    }

    internal void HandleGamepadState(InputGamePadState state, double timeSeconds)
    {
        if (!state.IsConnected)
        {
            ForgetGamepadInput();
            return;
        }

        HintType = state.DisplayType;
        UiRoot root = focus.GetFocusedRoot();
        // 同一根中的模态层也属于新的输入上下文，长按不能跨过弹窗。
        UiNode scope = root?.InputRouter.ActiveScope;
        bool handlesAnalog = scope?.GamepadAnalogRequested != null;
        GamepadCommand? gamepadCommand = gamepadInput.UpdateCommand(state, timeSeconds, scope, handlesAnalog);
        bool analogHandled = handlesAnalog && gamepadInput.IsReady && scope.GamepadAnalogRequested(state, timeSeconds);
        IsNavigationRepeat = gamepadInput.IsRepeat;
        UiScrollViewNode scrollTarget = GetGamepadTarget(scope, scope?.GamepadScrollTarget);
        UiCommand? scrollCommand = gamepadInput.UpdateScrollCommand(state, timeSeconds, scrollTarget);
        if (gamepadCommand.HasValue || scrollCommand.HasValue || analogHandled)
        {
            RememberGamepadInput(state);
        }

        // 建立焦点不需要新命令，也不改变等待回中的状态。
        if (handlesAnalog && (focus.Selected != root || root?.InputRouter.ActiveScope != scope)) return;
        RefreshGamepadFocus(root, scope);
        if (!gamepadCommand.HasValue && scrollCommand.HasValue)
        {
            UiNode actionTarget = GetGamepadTarget(scope, scope?.GamepadRightStickActionTarget);
            if (actionTarget != null)
            {
                if (!gamepadInput.IsScrollRepeat)
                {
                    actionTarget.PressAndActivate(root.InputRouter);
                }
            }
            else
            {
                scrollTarget.OnCommand(root.InputRouter, scrollCommand.Value);
            }
        }

        UiCommand? command = UiGamepadInput.ToUiCommand(gamepadCommand);
        if (root == null || scope == null || !gamepadCommand.HasValue || (!command.HasValue && scope.GamepadCommandRequested == null))
        {
            return;
        }

        UiInputRouter router = root.InputRouter;
        if (scope.GamepadCommandRequested?.Invoke(router, gamepadCommand.Value) == true || !command.HasValue)
        {
            return;
        }

        // 无可聚焦节点时仍把返回/翻页交给当前页面，不能掉进屏幕容器的其他页面。
        if (router.FocusedNode == null)
        {
            scope.RouteCommand(router, command.Value);
            return;
        }

        if (gamepadCommand is GamepadCommand.MovePrevious or GamepadCommand.MoveNext &&
            router.FocusedNode.RouteCommand(router, gamepadCommand == GamepadCommand.MovePrevious ? UiCommand.PreviousTab : UiCommand.NextTab))
            return;
        router.HandleCommand(command.Value, scope);
    }

    private static T GetGamepadTarget<T>(UiNode scope, T target) where T : UiNode =>
        UiInputScope.IsReachable(scope, target) ? target : null;
}
