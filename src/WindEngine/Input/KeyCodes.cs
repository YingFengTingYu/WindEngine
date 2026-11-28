namespace WindEngine
{
    public enum KeyCode
    {
        Unknown,
        Lbutton,
        Rbutton,
        Cancel,
        Mbutton,
        Back = 8,
        Tab,
        Clear = 12,
        Return,
        Shift = 16,
        Control,
        Menu,
        Pause,
        Capital,
        Kana,
        Hangeul = 21,
        Hangul = 21,
        Junja = 23,
        Final,
        Hanja,
        Kanji = 25,
        Escape = 27,
        Convert,
        Nonconvert,
        Accept,
        Modechange,
        Space,
        Prior,
        Next,
        End,
        Home,
        Left,
        Up,
        Right,
        Down,
        Select,
        Print,
        Execute,
        Snapshot,
        Insert,
        Delete,
        Help,
        Asciibegin,
        Asciiend = 90,
        Lwin,
        Rwin,
        Apps,
        Numpad0 = 96,
        Numpad1,
        Numpad2,
        Numpad3,
        Numpad4,
        Numpad5,
        Numpad6,
        Numpad7,
        Numpad8,
        Numpad9,
        Multiply,
        Add,
        Separator,
        Subtract,
        Decimal,
        Divide,
        F1,
        F2,
        F3,
        F4,
        F5,
        F6,
        F7,
        F8,
        F9,
        F10,
        F11,
        F12,
        F13,
        F14,
        F15,
        F16,
        F17,
        F18,
        F19,
        F20,
        F21,
        F22,
        F23,
        F24,
        Numlock = 144,
        Scroll,
        LShift = 160,
        RShift,
        Asciibegin2 = 179,
        Asciiend2 = 224
    }

    public static class KeyCodes
    {
        public const int MaxKeynameLen = 12;
        public static KeyNameEntry[] AKeyCodeArray =
        {
            new("UNKNOWN", KeyCode.Unknown),
            new("LBUTTON", KeyCode.Lbutton),
            new("RBUTTON", KeyCode.Rbutton),
            new("CANCEL", KeyCode.Cancel),
            new("MBUTTON", KeyCode.Mbutton),
            new("BACK", KeyCode.Back),
            new("TAB", KeyCode.Tab),
            new("CLEAR", KeyCode.Clear),
            new("RETURN", KeyCode.Return),
            new("SHIFT", KeyCode.Shift),
            new("CONTROL", KeyCode.Control),
            new("MENU", KeyCode.Menu),
            new("PAUSE", KeyCode.Pause),
            new("CAPITAL", KeyCode.Capital),
            new("KANA", KeyCode.Kana),
            new("HANGEUL", KeyCode.Hangeul),
            new("HANGUL", KeyCode.Hangul),
            new("JUNJA", KeyCode.Junja),
            new("FINAL", KeyCode.Final),
            new("HANJA", KeyCode.Hanja),
            new("KANJI", KeyCode.Kanji),
            new("ESCAPE", KeyCode.Escape),
            new("CONVERT", KeyCode.Convert),
            new("NONCONVERT", KeyCode.Nonconvert),
            new("ACCEPT", KeyCode.Accept),
            new("MODECHANGE", KeyCode.Modechange),
            new("SPACE", KeyCode.Space),
            new("PRIOR", KeyCode.Prior),
            new("NEXT", KeyCode.Next),
            new("END", KeyCode.End),
            new("HOME", KeyCode.Home),
            new("LEFT", KeyCode.Left),
            new("UP", KeyCode.Up),
            new("RIGHT", KeyCode.Right),
            new("DOWN", KeyCode.Down),
            new("SELECT", KeyCode.Select),
            new("PRINT", KeyCode.Print),
            new("EXECUTE", KeyCode.Execute),
            new("SNAPSHOT", KeyCode.Snapshot),
            new("INSERT", KeyCode.Insert),
            new("DELETE", KeyCode.Delete),
            new("HELP", KeyCode.Help),
            new("LWIN", KeyCode.Lwin),
            new("RWIN", KeyCode.Rwin),
            new("APPS", KeyCode.Apps),
            new("NUMPAD0", KeyCode.Numpad0),
            new("NUMPAD1", KeyCode.Numpad1),
            new("NUMPAD2", KeyCode.Numpad2),
            new("NUMPAD3", KeyCode.Numpad3),
            new("NUMPAD4", KeyCode.Numpad4),
            new("NUMPAD5", KeyCode.Numpad5),
            new("NUMPAD6", KeyCode.Numpad6),
            new("NUMPAD7", KeyCode.Numpad7),
            new("NUMPAD8", KeyCode.Numpad8),
            new("NUMPAD9", KeyCode.Numpad9),
            new("MULTIPLY", KeyCode.Multiply),
            new("ADD", KeyCode.Add),
            new("SEPARATOR", KeyCode.Separator),
            new("SUBTRACT", KeyCode.Subtract),
            new("DECIMAL", KeyCode.Decimal),
            new("DIVIDE", KeyCode.Divide),
            new("F1", KeyCode.F1),
            new("F2", KeyCode.F2),
            new("F3", KeyCode.F3),
            new("F4", KeyCode.F4),
            new("F5", KeyCode.F5),
            new("F6", KeyCode.F6),
            new("F7", KeyCode.F7),
            new("F8", KeyCode.F8),
            new("F9", KeyCode.F9),
            new("F10", KeyCode.F10),
            new("F11", KeyCode.F11),
            new("F12", KeyCode.F12),
            new("F13", KeyCode.F13),
            new("F14", KeyCode.F14),
            new("F15", KeyCode.F15),
            new("F16", KeyCode.F16),
            new("F17", KeyCode.F17),
            new("F18", KeyCode.F18),
            new("F19", KeyCode.F19),
            new("F20", KeyCode.F20),
            new("F21", KeyCode.F21),
            new("F22", KeyCode.F22),
            new("F23", KeyCode.F23),
            new("F24", KeyCode.F24),
            new("NUMLOCK", KeyCode.Numlock),
            new("SCROLL", KeyCode.Scroll)
        };
        public static KeyCode GetKeyCodeFromName(string keyName)
        {
            string aKeyName; // = new string(new char[MAX_KEYNAME_LEN]);
            if (keyName.Length >= MaxKeynameLen - 1)
            {
                return KeyCode.Unknown;
            }

            aKeyName = keyName.ToUpper();
            if (keyName.Length == 1)
            {
                byte aKeyNameChar = (byte)aKeyName[0];
                if (aKeyNameChar >= (byte)KeyCode.Asciibegin && aKeyNameChar <= (byte)KeyCode.Asciiend)
                {
                    return (KeyCode)aKeyNameChar;
                }

                if (aKeyNameChar >= (byte)KeyCode.Asciibegin2 - 0x80 && aKeyNameChar <= (byte)KeyCode.Asciiend2 - 0x80)
                {
                    return (KeyCode)(aKeyNameChar + 0x80);
                }
            }

            for (int i = 0; i < AKeyCodeArray.Length; i++)
            {
                if (string.Compare(aKeyName, AKeyCodeArray[i].KeyName) == 0)
                {
                    return AKeyCodeArray[i].KeyCode;
                }
            }

            return KeyCode.Unknown;
        }

        public static string GetKeyNameFromCode(KeyCode keyCode)
        {
            if (keyCode >= KeyCode.Asciibegin && keyCode <= KeyCode.Asciiend)
            {
                char[] aStr =
                {
                    (char)keyCode,
                    '\0'
                };
                return aStr.ToString();
            }

            if (keyCode >= KeyCode.Asciibegin2 && keyCode <= KeyCode.Asciiend2)
            {
                char[] aStr =
                {
                    (char)((byte)keyCode - 0x80),
                    '\0'
                };
                return aStr.ToString();
            }

            //C++ TO C# CONVERTER WARNING: This 'sizeof' ratio was replaced with a direct reference to the array length:
            //ORIGINAL LINE: for (int i = 0; i < sizeof(aKeyCodeArray)/sizeof(aKeyCodeArray[0]); i++)
            for (int i = 0; i < AKeyCodeArray.Length; i++)
            {
                if (keyCode == AKeyCodeArray[i].KeyCode)
                {
                    return AKeyCodeArray[i].KeyName;
                }
            }

            return "UNKNOWN";
        }

        public class KeyNameEntry
        {
            public KeyCode KeyCode;
            public string KeyName = new(new char[MaxKeynameLen]);
            public KeyNameEntry(string keyName, KeyCode keyCode)
            {
                this.KeyName = keyName;
                this.KeyCode = keyCode;
            }
        }
    }
}
