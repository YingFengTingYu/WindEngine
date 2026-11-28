using System;
using System.Collections.Generic;

namespace WindEngine
{
    // 由本地双人配置或单人／联机的键盘手柄模式使用；保留设备身份，模态切换时输出回中状态。
    internal sealed class KeyboardGamepadInput
    {
        internal const int DeviceId = int.MinValue;
        private readonly HashSet<KeyCode> consumedKeys = [];
        private object context;
        private bool enabled;
        private bool waitForNeutral = true;
        internal bool HasConsumedKeys => this.consumedKeys.Count > 0;

        internal bool Consumes(KeyCode key) => this.consumedKeys.Contains(key);
        internal void Consume(KeyCode key) => this.consumedKeys.Add(key);
        internal bool Release(KeyCode key) => this.consumedKeys.Remove(key);
        internal void Reset()
        {
            this.context = null;
            this.waitForNeutral = true;
        }

        internal InputGamePadPair Update(InputGamePadPair physical, InputKeyboardState keyboard, bool keyboardEnabled, object inputContext, bool currentPlayerKeyboard = false)
        {
            if (this.enabled != keyboardEnabled)
            {
                this.enabled = keyboardEnabled;
                Reset();
            }

            if (!this.enabled && !currentPlayerKeyboard)
            {
                Reset();
                return physical;
            }

            if (!keyboard.IsKeyUp(KeyCode.Control) || !keyboard.IsKeyUp(KeyCode.Menu))
            {
                inputContext = null;
            }

            if (!ReferenceEquals(this.context, inputContext))
            {
                Reset();
                this.context = inputContext;
            }

            bool neutral = true;
            foreach (KeyCode key in keyboard.PressedKeys)
            {
                if (KeyboardGamepadBindings.IsBound(key))
                {
                    neutral = false;
                    if (this.context != null)
                    {
                        this.consumedKeys.Add(key);
                    }
                }
            }

            InputGamePadState state = CreateState(keyboard);
            if (this.context == null || this.waitForNeutral)
            {
                this.waitForNeutral = this.context == null || !neutral;
                state = CreateState(InputKeyboardState.Empty);
            }

            return physical with
            {
                Keyboard = state
            };
        }

        internal static InputGamePadState CreateState(InputKeyboardState keyboard)
        {
            InputGamePadButtons buttons = InputGamePadButtons.None;
            Add(KeyboardGamepadControl.A, InputGamePadButtons.A);
            Add(KeyboardGamepadControl.B, InputGamePadButtons.B);
            Add(KeyboardGamepadControl.X, InputGamePadButtons.X);
            Add(KeyboardGamepadControl.Y, InputGamePadButtons.Y);
            Add(KeyboardGamepadControl.LeftShoulder, InputGamePadButtons.LeftShoulder);
            Add(KeyboardGamepadControl.RightShoulder, InputGamePadButtons.RightShoulder);
            Add(KeyboardGamepadControl.Start, InputGamePadButtons.Start);
            Add(KeyboardGamepadControl.Back, InputGamePadButtons.Back);
            int dx = Down(KeyboardGamepadControl.DPadRight) - Down(KeyboardGamepadControl.DPadLeft);
            int dy = Down(KeyboardGamepadControl.DPadUp) - Down(KeyboardGamepadControl.DPadDown);
            if (dx < 0)
            {
                buttons |= InputGamePadButtons.DPadLeft;
            }

            if (dx > 0)
            {
                buttons |= InputGamePadButtons.DPadRight;
            }

            if (dy < 0)
            {
                buttons |= InputGamePadButtons.DPadDown;
            }

            if (dy > 0)
            {
                buttons |= InputGamePadButtons.DPadUp;
            }

            return new InputGamePadState(DeviceId, buttons, Stick(KeyboardGamepadControl.LeftUp, KeyboardGamepadControl.LeftDown, KeyboardGamepadControl.LeftLeft, KeyboardGamepadControl.LeftRight), Down(KeyboardGamepadControl.LeftTrigger), Down(KeyboardGamepadControl.RightTrigger), Stick(KeyboardGamepadControl.RightUp, KeyboardGamepadControl.RightDown, KeyboardGamepadControl.RightLeft, KeyboardGamepadControl.RightRight))
            {
                IsKeyboard = true
            };
            int Down(KeyboardGamepadControl control)
            {
                KeyCode key = KeyboardGamepadBindings.GetKey(control);
                return key != KeyCode.Unknown && !keyboard.IsKeyUp(key) ? 1 : 0;
            }

            void Add(KeyboardGamepadControl control, InputGamePadButtons button)
            {
                if (Down(control) != 0)
                {
                    buttons |= button;
                }
            }

            InputPoint Stick(KeyboardGamepadControl up, KeyboardGamepadControl down, KeyboardGamepadControl left, KeyboardGamepadControl right)
            {
                float x = Down(right) - Down(left);
                float y = Down(up) - Down(down);
                float length = Math.Max(1f, MathF.Sqrt(x * x + y * y));
                return new(x / length, y / length);
            }
        }
    }
}
