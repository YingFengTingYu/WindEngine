using WindEngine.Input;

namespace WindEngine.Platforms.Vita.Homebrew;

// Same USB HID usage mapping as SwitchInputSource. Modifier bits 8 and 10 are CapsLock and NumLock.
internal static class VitaHidKeys
{
    internal static KeyCode MapKey(int scan, ulong modifiers = 1UL << 10)
    {
        if (scan is >= 4 and <= 29)
        {
            return (KeyCode)('A' + scan - 4);
        }

        if (scan is >= 30 and <= 38)
        {
            return (KeyCode)('1' + scan - 30);
        }

        if (scan is >= 58 and <= 69)
        {
            return KeyCode.F1 + scan - 58;
        }

        if (scan is >= 89 and <= 99 && (modifiers & (1UL << 10)) == 0)
        {
            return scan switch
            {
                89 => KeyCode.End,
                90 => KeyCode.Down,
                91 => KeyCode.Next,
                92 => KeyCode.Left,
                93 => KeyCode.Clear,
                94 => KeyCode.Right,
                95 => KeyCode.Home,
                96 => KeyCode.Up,
                97 => KeyCode.Prior,
                98 => KeyCode.Insert,
                99 => KeyCode.Delete,
                _ => KeyCode.Unknown
            };
        }

        if (scan is >= 89 and <= 97)
        {
            return KeyCode.Numpad1 + scan - 89;
        }

        if (scan is >= 104 and <= 115)
        {
            return KeyCode.F13 + scan - 104;
        }

        return scan switch
        {
            39 => (KeyCode)'0',
            40 or 88 => KeyCode.Return,
            41 => KeyCode.Escape,
            42 => KeyCode.Back,
            43 => KeyCode.Tab,
            44 => KeyCode.Space,
            45 => (KeyCode)189,
            46 or 103 => (KeyCode)187,
            47 => (KeyCode)219,
            48 => (KeyCode)221,
            49 or 137 => (KeyCode)220,
            50 => (KeyCode)222,
            51 => (KeyCode)186,
            52 => (KeyCode)222,
            53 => (KeyCode)192,
            54 => (KeyCode)188,
            55 => (KeyCode)190,
            56 => (KeyCode)191,
            57 => KeyCode.Capital,
            70 => KeyCode.Snapshot,
            71 => KeyCode.Scroll,
            72 => KeyCode.Pause,
            73 => KeyCode.Insert,
            74 => KeyCode.Home,
            75 => KeyCode.Prior,
            76 => KeyCode.Delete,
            77 => KeyCode.End,
            78 => KeyCode.Next,
            79 => KeyCode.Right,
            80 => KeyCode.Left,
            81 => KeyCode.Down,
            82 => KeyCode.Up,
            83 => KeyCode.Numlock,
            84 => KeyCode.Divide,
            85 => KeyCode.Multiply,
            86 => KeyCode.Subtract,
            87 => KeyCode.Add,
            98 => KeyCode.Numpad0,
            99 => KeyCode.Decimal,
            100 or 135 => (KeyCode)226,
            101 => KeyCode.Apps,
            133 or 140 => KeyCode.Separator,
            136 or 144 or 146 or 147 => KeyCode.Kana,
            138 => KeyCode.Convert,
            139 => KeyCode.Nonconvert,
            145 => KeyCode.Hanja,
            148 => KeyCode.Modechange,
            224 or 228 => KeyCode.Control,
            225 => KeyCode.LShift,
            229 => KeyCode.RShift,
            226 or 230 => KeyCode.Menu,
            227 => KeyCode.Lwin,
            231 => KeyCode.Rwin,
            _ => KeyCode.Unknown
        };
    }

    // Physical HID usages use a US layout. Non-US text uses the system IME.
    // Editing commands remain KeyDown events; emitting Backspace/Return here would apply them twice.
    internal static char TranslateCharacter(int scan, ulong modifiers)
    {
        if ((modifiers & 0x1d) != 0)
        {
            return '\0';
        } // Ctrl, Alt and GUI are shortcuts.

        bool shift = (modifiers & 2) != 0;
        if (scan is >= 4 and <= 29)
        {
            bool upper = shift ^ ((modifiers & (1UL << 8)) != 0);
            return (char)((upper ? 'A' : 'a') + scan - 4);
        }

        if (scan is >= 30 and <= 39)
        {
            return (shift ? "!@#$%^&*()" : "1234567890")[scan - 30];
        }

        if (scan is >= 89 and <= 99 && (modifiers & (1UL << 10)) != 0)
        {
            return "1234567890."[scan - 89];
        }

        return scan switch
        {
            44 => ' ',
            45 => shift ? '_' : '-',
            46 => shift ? '+' : '=',
            47 => shift ? '{' : '[',
            48 => shift ? '}' : ']',
            49 or 100 => shift ? '|' : '\\',
            50 => shift ? '~' : '#',
            51 => shift ? ':' : ';',
            52 => shift ? '"' : '\'',
            53 => shift ? '~' : '`',
            54 => shift ? '<' : ',',
            55 => shift ? '>' : '.',
            56 => shift ? '?' : '/',
            84 => '/',
            85 => '*',
            86 => '-',
            87 => '+',
            103 => '=',
            133 or 140 => ',',
            _ => '\0'
        };
    }
}
