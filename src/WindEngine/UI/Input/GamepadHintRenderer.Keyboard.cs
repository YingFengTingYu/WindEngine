using WindEngine.Input;
using WindEngine.Graphics.Drawing;
using System;
using System.Collections.Generic;
using WindEngine.Fonts;

namespace WindEngine.UI.Input
{
    internal sealed partial class GamepadHintRenderer
    {
        // 键名从固定映射读取，提示与实际输入共用同一份定义。
        private readonly Dictionary<GamepadGlyph, string> keyboardLabels = new()
        {
            [GamepadGlyph.Confirm] = Key(KeyboardGamepadControl.A),
            [GamepadGlyph.Back] = Key(KeyboardGamepadControl.B),
            [GamepadGlyph.Action] = Key(KeyboardGamepadControl.X),
            [GamepadGlyph.Alternate] = Key(KeyboardGamepadControl.Y),
            [GamepadGlyph.LeftShoulder] = Key(KeyboardGamepadControl.LeftShoulder),
            [GamepadGlyph.RightShoulder] = Key(KeyboardGamepadControl.RightShoulder),
            [GamepadGlyph.LeftTrigger] = Key(KeyboardGamepadControl.LeftTrigger),
            [GamepadGlyph.RightTrigger] = Key(KeyboardGamepadControl.RightTrigger),
            [GamepadGlyph.Menu] = Key(KeyboardGamepadControl.Start),
            [GamepadGlyph.View] = Key(KeyboardGamepadControl.Back),
            [GamepadGlyph.LeftStick] = Key(KeyboardGamepadControl.LeftUp) + Key(KeyboardGamepadControl.LeftLeft) + Key(KeyboardGamepadControl.LeftDown) + Key(KeyboardGamepadControl.LeftRight),
            [GamepadGlyph.DPad] = "↑↓←→",
            [GamepadGlyph.RightStick] = "Num 8/2/4/6",
            [GamepadGlyph.RightStickUp] = Key(KeyboardGamepadControl.RightUp),
            [GamepadGlyph.RightStickDown] = Key(KeyboardGamepadControl.RightDown)
        };
        private static string Key(KeyboardGamepadControl control)
        {
            KeyCode key = KeyboardGamepadBindings.GetKey(control);
            if (key is >= KeyCode.Numpad0 and <= KeyCode.Numpad9)
            {
                return "Num " + ((int)key - (int)KeyCode.Numpad0);
            }

            return key switch
            {
                KeyCode.Return => "Enter",
                KeyCode.Back => "Backspace",
                _ => ((char)key).ToString()
            };
        }

        internal string GetKeyboardLabel(GamepadGlyph glyph) => this.keyboardLabels[glyph];
        internal int GetGlyphWidth(GamepadGlyph glyph, Font keyFont, int size, bool keyboard) => keyboard && keyFont != null ? GetKeyboardGlyphWidth(glyph, keyFont, size) + 3 : size;
        private int GetKeyboardGlyphWidth(GamepadGlyph glyph, Font font, int size) => GetKeycapWidth(GetKeyboardLabel(glyph), font, size);
        internal int GetKeycapWidth(string label, Font font, int size) => Math.Max(size, (int)Math.Ceiling(keycap.Get(font, label).Width) + 12);
        private void DrawKeyboardGlyph(DrawingContext g, GamepadGlyph glyph, int x, int y, int size)
        {
            DrawKeycap(g, GetKeyboardLabel(glyph), x, y, size);
        }

        internal void DrawKeycap(DrawingContext g, string label, int x, int y, int size)
        {
            Font font = this.services.HintFont;
            if (font == null)
            {
                return;
            }

            int width = GetKeycapWidth(label, font, size);
            using var scope = g.Borrow();
            DrawingContext key = scope.Graphics;
            key.SetColor(new Color(25, 30, 34, 225));
            key.FillRect(x, y + 2, width, size - 2);
            key.SetColor(new Color(170, 170, 156));
            key.FillRect(x + 1, y + 1, width - 2, size - 3);
            key.SetColor(new Color(246, 241, 215));
            key.FillRect(x + 2, y + 1, width - 4, size - 6);
            key.SetFont(font);
            key.SetColor(new Color(35, 40, 43));
            var run = keycap.Get(font, label);
            key.DrawPreparedRun(run, x + (width - run.Width) / 2, y + (size - font.LayoutHeight) / 2 + font.LayoutAscent - 2, 1, 1);
        }
    }
}
