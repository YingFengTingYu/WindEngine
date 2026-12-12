using System;

namespace WindEngine.Input
{
    public enum KeyboardGamepadControl
    {
        LeftUp,
        LeftDown,
        LeftLeft,
        LeftRight,
        DPadUp,
        DPadDown,
        DPadLeft,
        DPadRight,
        RightUp,
        RightDown,
        RightLeft,
        RightRight,
        A,
        B,
        X,
        Y,
        LeftShoulder,
        RightShoulder,
        LeftTrigger,
        RightTrigger,
        Start,
        Back
    }

    public static class KeyboardGamepadBindings
    {
        public static KeyCode GetKey(KeyboardGamepadControl control)
        {
            return control switch
            {
                KeyboardGamepadControl.LeftUp => (KeyCode)'W',
                KeyboardGamepadControl.LeftDown => (KeyCode)'S',
                KeyboardGamepadControl.LeftLeft => (KeyCode)'A',
                KeyboardGamepadControl.LeftRight => (KeyCode)'D',
                KeyboardGamepadControl.DPadUp => KeyCode.Up,
                KeyboardGamepadControl.DPadDown => KeyCode.Down,
                KeyboardGamepadControl.DPadLeft => KeyCode.Left,
                KeyboardGamepadControl.DPadRight => KeyCode.Right,
                KeyboardGamepadControl.RightUp => KeyCode.Numpad8,
                KeyboardGamepadControl.RightDown => KeyCode.Numpad2,
                KeyboardGamepadControl.RightLeft => KeyCode.Numpad4,
                KeyboardGamepadControl.RightRight => KeyCode.Numpad6,
                KeyboardGamepadControl.A => (KeyCode)'J',
                KeyboardGamepadControl.B => (KeyCode)'K',
                KeyboardGamepadControl.X => (KeyCode)'U',
                KeyboardGamepadControl.Y => (KeyCode)'I',
                KeyboardGamepadControl.LeftShoulder => (KeyCode)'Q',
                KeyboardGamepadControl.RightShoulder => (KeyCode)'E',
                KeyboardGamepadControl.LeftTrigger => (KeyCode)'Z',
                KeyboardGamepadControl.RightTrigger => (KeyCode)'C',
                KeyboardGamepadControl.Start => KeyCode.Return,
                KeyboardGamepadControl.Back => KeyCode.Back,
                _ => KeyCode.Unknown
            };
        }

        /// <summary>Opt-in virtual pad. Does not occupy a physical slot or consume keyboard events.</summary>
        public static InputGamePadState CreateState(InputKeyboardState keyboard)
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

            return new InputGamePadState(int.MinValue, buttons, Stick(KeyboardGamepadControl.LeftUp, KeyboardGamepadControl.LeftDown, KeyboardGamepadControl.LeftLeft, KeyboardGamepadControl.LeftRight), Down(KeyboardGamepadControl.LeftTrigger), Down(KeyboardGamepadControl.RightTrigger), Stick(KeyboardGamepadControl.RightUp, KeyboardGamepadControl.RightDown, KeyboardGamepadControl.RightLeft, KeyboardGamepadControl.RightRight))
            {
                IsKeyboard = true
            };
            int Down(KeyboardGamepadControl control)
            {
                KeyCode key = GetKey(control);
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
