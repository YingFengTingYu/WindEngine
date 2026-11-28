using System;

namespace WindEngine
{
    internal enum KeyboardGamepadControl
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

    internal static class KeyboardGamepadBindings
    {
        internal static readonly KeyboardGamepadControl[] Controls = Enum.GetValues<KeyboardGamepadControl>();
        internal static KeyCode GetKey(KeyboardGamepadControl control)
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

        internal static bool IsBound(KeyCode key)
        {
            if (key == KeyCode.Unknown)
            {
                return false;
            }

            foreach (KeyboardGamepadControl control in Controls)
            {
                if (GetKey(control) == key)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
