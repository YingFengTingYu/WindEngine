using WindEngine.Input;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;

namespace WindEngine.UI.Input;

internal sealed class UiKeyboardRouter(UiRoot root)
{
    private UiInputRouter InputRouter => root.InputRouter;
    private const int KeyRepeatInitialDelayUpdates = 24;
    private const int KeyRepeatIntervalUpdates = 3;
    private KeyCode repeatingKey = KeyCode.Unknown;
    private UiTextInputNode repeatingTextInput;
    private int keyRepeatUpdateCount;
    private KeyCode navigationRepeatKey = KeyCode.Unknown;
    private UiNode navigationRepeatNode;
    private double nextNavigationRepeatTime;

    internal void Update(double timeSeconds)
    {
        UpdateKeyRepeat();
        UpdateNavigationRepeat(timeSeconds);
    }

    internal void Cancel()
    {
        StopKeyRepeat();
        StopNavigationRepeat();
    }

    internal bool KeyDown(KeyCode key)
    {
        // 平台的重复 KeyDown 不能与共享层的定时连发叠加。
        if (navigationRepeatKey != KeyCode.Unknown && key == navigationRepeatKey)
        {
            return true;
        }

        if (key is not (KeyCode.Shift or KeyCode.Control or KeyCode.Menu))
        {
            StopNavigationRepeat();
        }

        UiCommand? command = ToCommand(key);
        if (InputRouter.GetValidFocus() is UiTextInputNode textInput)
        {
            bool textInputHandled = InputRouter.HandleKeyDown(key);
            UpdateHeldRepeatKey(key, textInputHandled);
            bool hasVerticalTarget = !textInput.IsComposing && (key == KeyCode.Up && textInput.Navigation.Up != null || key == KeyCode.Down && textInput.Navigation.Down != null);
            if (!textInputHandled && command.HasValue && (key is KeyCode.Tab or KeyCode.Escape || hasVerticalTarget))
            {
                InputRouter.HandleCommand(command.Value);
            }

            return true;
        }

        var registration = root.Registration;
        var modal = InputRouter.Modal;
        if (modal == null) root.RaiseKeyDown(key);
        if (registration != root.Registration || modal != InputRouter.Modal) return true;
        bool handled = InputRouter.HandleKeyDown(key);
        UpdateHeldRepeatKey(key, handled);
        if (!handled && command.HasValue)
        {
            handled = InputRouter.HandleCommand(command.Value);
            if (handled && IsNavigationRepeatKey(key) && InputRouter.FocusedNode is not UiTextInputNode)
            {
                navigationRepeatKey = key;
                navigationRepeatNode = InputRouter.FocusedNode;
                nextNavigationRepeatTime = UiRoot.GetInputTimestampSeconds() + GamepadNavigationInput.RepeatDelaySeconds;
            }
        }

        return handled || modal != null;
    }

    internal void KeyUp(KeyCode key)
    {
        if (navigationRepeatKey == key)
        {
            StopNavigationRepeat();
        }

        if (repeatingKey == key)
        {
            StopKeyRepeat();
        }

        InputRouter.HandleKeyUp(key);
    }

    internal void KeyChar(TextCharacter character)
    {
        if (character == '\b' && repeatingKey == KeyCode.Back)
        {
            keyRepeatUpdateCount = 0;
        }

        if (InputRouter.GetValidFocus() is UiTextInputNode)
        {
            InputRouter.HandleTextInput(character);
            return;
        }

        var registration = root.Registration;
        if (InputRouter.Modal == null) root.RaiseKeyChar(character);
        if (registration == root.Registration) InputRouter.HandleTextInput(character);
    }

    private UiCommand? ToCommand(KeyCode key)
    {
        return key switch
        {
            KeyCode.Left => UiCommand.MoveLeft,
            KeyCode.Right => UiCommand.MoveRight,
            KeyCode.Up => UiCommand.MoveUp,
            KeyCode.Down => UiCommand.MoveDown,
            KeyCode.Tab => IsShiftDown() ? UiCommand.MovePrevious : UiCommand.MoveNext,
            KeyCode.Return => UiCommand.Activate,
            KeyCode.Space => UiCommand.Activate,
            KeyCode.Escape => UiCommand.Cancel,
            KeyCode.Prior => UiCommand.PageUp,
            KeyCode.Next => UiCommand.PageDown,
            _ => null
        };
    }

    private bool IsShiftDown()
    {
        bool[] keyDown = root.Services?.KeyDown;
        int shiftKey = (int)KeyCode.Shift;
        return keyDown != null && shiftKey >= 0 && shiftKey < keyDown.Length && keyDown[shiftKey];
    }

    private void UpdateHeldRepeatKey(KeyCode key, bool handled)
    {
        if (!handled || !IsTextInputRepeatKey(key) || InputRouter.FocusedNode is not UiTextInputNode textInput)
        {
            if (repeatingKey == key)
            {
                StopKeyRepeat();
            }

            return;
        }

        repeatingKey = key;
        repeatingTextInput = textInput;
        keyRepeatUpdateCount = 0;
    }

    private static bool IsNavigationRepeatKey(KeyCode key)
    {
        return key is KeyCode.Left or KeyCode.Right or KeyCode.Up or KeyCode.Down or KeyCode.Tab or KeyCode.Prior or KeyCode.Next;
    }

    private void StopNavigationRepeat()
    {
        navigationRepeatKey = KeyCode.Unknown;
        navigationRepeatNode = null;
    }

    private void UpdateNavigationRepeat(double timeSeconds)
    {
        if (navigationRepeatKey == KeyCode.Unknown)
        {
            return;
        }

        // 只允许连发自身引起的焦点移动；鼠标、弹窗和页面切换后不延续旧按键。
        if (!root.IsVisible || root.IsDisabled || InputRouter.FocusedNode != navigationRepeatNode || !InputRouter.CanFocus(navigationRepeatNode))
        {
            StopNavigationRepeat();
            return;
        }

        if (timeSeconds < nextNavigationRepeatTime)
        {
            return;
        }

        // 与手柄一致：卡顿后每次更新最多执行一次，不补发积压命令。
        nextNavigationRepeatTime = timeSeconds + GamepadNavigationInput.RepeatIntervalSeconds;
        if (!InputRouter.HandleCommand(ToCommand(navigationRepeatKey).Value) || InputRouter.FocusedNode is UiTextInputNode)
        {
            StopNavigationRepeat();
            return;
        }

        navigationRepeatNode = InputRouter.FocusedNode;
    }

    private void UpdateKeyRepeat()
    {
        if (repeatingKey == KeyCode.Unknown)
        {
            return;
        }

        if (!root.IsVisible || root.IsDisabled || InputRouter.GetValidFocus() != repeatingTextInput)
        {
            StopKeyRepeat();
            return;
        }

        keyRepeatUpdateCount++;
        if (keyRepeatUpdateCount < KeyRepeatInitialDelayUpdates || (keyRepeatUpdateCount - KeyRepeatInitialDelayUpdates) % KeyRepeatIntervalUpdates != 0)
        {
            return;
        }

        if (!InputRouter.HandleKeyDown(repeatingKey))
        {
            StopKeyRepeat();
        }
    }

    private static bool IsTextInputRepeatKey(KeyCode key)
    {
        return key is KeyCode.Back or KeyCode.Delete;
    }

    private void StopKeyRepeat()
    {
        repeatingKey = KeyCode.Unknown;
        repeatingTextInput = null;
        keyRepeatUpdateCount = 0;
    }
}
