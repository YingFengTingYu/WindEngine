using System;

namespace WindEngine
{
    // UI 导航的按下沿、死区、连发及上下文隔离；游戏控制使用原始输入状态。
    internal sealed class GamepadNavigationInput
    {
        private const float PressThreshold = 0.55f;
        private const float ReleaseThreshold = 0.35f;
        internal const double RepeatDelaySeconds = 0.4;
        internal const double RepeatIntervalSeconds = 0.09;
        private object context;
        private int? deviceId;
        private bool waitForNeutral = true;
        private InputGamePadButtons previousButtons;
        private GamepadCommand? stickDirection;
        private GamepadCommand? repeatingCommand;
        private double nextRepeatTime;
        internal bool IsReady => this.deviceId.HasValue && !this.waitForNeutral;
        internal bool IsRepeat { get; private set; }

        public void Reset()
        {
            this.context = null;
            this.deviceId = null;
            this.previousButtons = InputGamePadButtons.None;
            this.stickDirection = null;
            this.repeatingCommand = null;
            this.waitForNeutral = true;
        }

        public GamepadCommand? Update(InputGamePadState state, double timeSeconds, object inputContext, bool preciseAnalogNeutral = false, bool continuousAnalog = false)
        {
            IsRepeat = false;
            if (!state.IsConnected)
            {
                Reset();
                return null;
            }

            if (this.deviceId != state.DeviceId || !ReferenceEquals(this.context, inputContext))
            {
                Reset();
                this.deviceId = state.DeviceId;
                this.context = inputContext;
            }

            InputGamePadButtons buttons = state.Buttons;
            if (state.BackButton == InputButtonState.Pressed)
            {
                buttons |= InputGamePadButtons.Back;
            }

            bool analogMotion = continuousAnalog;
            this.stickDirection = analogMotion ? null : GetStickDirection(state.LeftStick, this.stickDirection);
            bool neutral = buttons == InputGamePadButtons.None && this.stickDirection == null && state.LeftTrigger < ReleaseThreshold && state.RightTrigger < ReleaseThreshold && IsAnalogStickNeutral(state.RightStick, preciseAnalogNeutral ? 0.2f : ReleaseThreshold) && (!preciseAnalogNeutral || (analogMotion ? ApplyRadialDeadZone(state.LeftStick) == default : IsAnalogStickNeutral(state.LeftStick, 0.2f)));
            InputGamePadButtons pressed = buttons & ~this.previousButtons;
            this.previousButtons = buttons;
            if (inputContext == null || this.waitForNeutral)
            {
                this.waitForNeutral = inputContext == null || !neutral;
                return null;
            }

            // 动作不连发；取消和暂停优先，不能松开一个键后补发另一个动作。
            const InputGamePadButtons actions = InputGamePadButtons.A | InputGamePadButtons.B | InputGamePadButtons.Back | InputGamePadButtons.Start | InputGamePadButtons.X | InputGamePadButtons.Y;
            if ((buttons & actions) != 0)
            {
                this.repeatingCommand = null;
                if ((pressed & InputGamePadButtons.Start) != 0)
                {
                    return GamepadCommand.Start;
                }

                if ((pressed & InputGamePadButtons.Back) != 0)
                {
                    return GamepadCommand.Pause;
                }

                if ((buttons & (InputGamePadButtons.Back | InputGamePadButtons.Start)) != 0)
                {
                    return null;
                }

                if ((buttons & InputGamePadButtons.B) != 0)
                {
                    return (pressed & InputGamePadButtons.B) != 0 ? GamepadCommand.Back : null;
                }

                if ((buttons & InputGamePadButtons.X) != 0)
                {
                    if ((pressed & InputGamePadButtons.X) != 0)
                    {
                        return GamepadCommand.SecondaryAction;
                    }

                    return null;
                }
                else if ((buttons & InputGamePadButtons.Y) != 0)
                {
                    if ((pressed & InputGamePadButtons.Y) != 0)
                    {
                        return GamepadCommand.AlternateAction;
                    }

                    return null;
                }
                else
                {
                    return (pressed & InputGamePadButtons.A) != 0 ? GamepadCommand.Activate : null;
                }
            }

            GamepadCommand? command = GetNavigationCommand(state, buttons);
            if (command != this.repeatingCommand)
            {
                this.repeatingCommand = command;
                this.nextRepeatTime = timeSeconds + RepeatDelaySeconds;
                return command;
            }

            if (command.HasValue && timeSeconds >= this.nextRepeatTime)
            {
                IsRepeat = true;
                // 低帧率或调试暂停后每帧最多发出一次，避免积压连发。
                this.nextRepeatTime = timeSeconds + RepeatIntervalSeconds;
                return command;
            }

            return null;
        }

        private GamepadCommand? GetNavigationCommand(InputGamePadState state, InputGamePadButtons buttons)
        {
            bool previous = (buttons & InputGamePadButtons.LeftShoulder) != 0;
            bool next = (buttons & InputGamePadButtons.RightShoulder) != 0;
            if (previous || next)
            {
                return previous == next ? null : previous ? GamepadCommand.MovePrevious : GamepadCommand.MoveNext;
            }

            bool pageUp = state.LeftTrigger >= (this.repeatingCommand == GamepadCommand.PageUp ? ReleaseThreshold : PressThreshold);
            bool pageDown = state.RightTrigger >= (this.repeatingCommand == GamepadCommand.PageDown ? ReleaseThreshold : PressThreshold);
            if (pageUp || pageDown)
            {
                return pageUp == pageDown ? null : pageUp ? GamepadCommand.PageUp : GamepadCommand.PageDown;
            }

            bool left = (buttons & InputGamePadButtons.DPadLeft) != 0;
            bool right = (buttons & InputGamePadButtons.DPadRight) != 0;
            bool up = (buttons & InputGamePadButtons.DPadUp) != 0;
            bool down = (buttons & InputGamePadButtons.DPadDown) != 0;
            if (left || right || up || down)
            {
                if (up != down)
                {
                    return up ? GamepadCommand.MoveUp : GamepadCommand.MoveDown;
                }

                return left == right ? null : left ? GamepadCommand.MoveLeft : GamepadCommand.MoveRight;
            }

            return this.stickDirection;
        }

        internal static InputPoint ApplyRadialDeadZone(InputPoint stick)
        {
            // TV 控制器逐轴截断，不把死区外的幅度重新映射到 0～1。
            float x = float.IsFinite(stick.X) ? Math.Clamp(stick.X, -1f, 1f) : 0f;
            float y = float.IsFinite(stick.Y) ? Math.Clamp(stick.Y, -1f, 1f) : 0f;
            return new InputPoint(Math.Abs(x) < 0.274f ? 0f : x, Math.Abs(y) < 0.274f ? 0f : y);
        }

        private static bool IsAnalogStickNeutral(InputPoint stick, float threshold)
        {
            float x = float.IsFinite(stick.X) ? Math.Clamp(stick.X, -1f, 1f) : 0f;
            float y = float.IsFinite(stick.Y) ? Math.Clamp(stick.Y, -1f, 1f) : 0f;
            return x * x + y * y <= threshold * threshold;
        }

        private static GamepadCommand? GetStickDirection(InputPoint stick, GamepadCommand? previous)
        {
            float x = float.IsFinite(stick.X) ? Math.Clamp(stick.X, -1f, 1f) : 0f;
            float y = float.IsFinite(stick.Y) ? Math.Clamp(stick.Y, -1f, 1f) : 0f;
            float heldAxis = previous switch
            {
                GamepadCommand.MoveLeft => -x,
                GamepadCommand.MoveRight => x,
                GamepadCommand.MoveUp => y,
                GamepadCommand.MoveDown => -y,
                _ => 0f
            };
            float crossAxis = previous is GamepadCommand.MoveLeft or GamepadCommand.MoveRight ? Math.Abs(y) : Math.Abs(x);
            if (heldAxis >= ReleaseThreshold && crossAxis < heldAxis + 0.15f)
            {
                return previous;
            }

            if (Math.Max(Math.Abs(x), Math.Abs(y)) < PressThreshold)
            {
                return null;
            }

            return Math.Abs(x) > Math.Abs(y) ? x < 0f ? GamepadCommand.MoveLeft : GamepadCommand.MoveRight : y < 0f ? GamepadCommand.MoveDown : GamepadCommand.MoveUp;
        }
    }
}
