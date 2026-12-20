using WindEngine.Input;

namespace WindEngine.UI.Input
{
    public enum UiInputMethod
    {
        None,
        Pointer,
        Keyboard,
        Gamepad,
        KeyboardGamepad
    }

    // 素材的单元格已经按逻辑键位排列，包括 Nintendo 与横握 Joy-Con。
    public enum GamepadGlyph
    {
        Confirm = 0,
        Back = 1,
        Action = 2,
        Alternate = 3,
        RightStickUp = 14,
        RightStick = 16,
        RightStickDown = 18,
        LeftTrigger = 21,
        RightTrigger = 22,
        LeftShoulder = 23,
        RightShoulder = 24,
        View = 25,
        Menu = 26,
        DPad = 28,
        LeftStick = 29
    }

    public readonly record struct GamepadHintSource(InputGamePadType Type, bool Keyboard = false);
    public readonly record struct GamepadHint(GamepadGlyph Glyph, string? TextKey = null, GamepadGlyph? SecondGlyph = null, GamepadHintSource? FirstSource = null, GamepadHintSource? SecondSource = null);
    public enum GamepadHintPlacement
    {
        Auto,
        Top,
        Bottom,
        Left,
        Right
    }
}
