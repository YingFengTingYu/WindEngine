namespace WindEngine.Text.Shaping.Scripts;

internal enum IndicPosition : byte
{
    Reph, LeftVowel, BeforeBase, Base, AboveVowel, AboveSign, BelowBase, BelowVowel, AfterBase, Vowel, Sign
}

[Flags]
internal enum IndicForm : byte { None = 0, Half = 1, Below = 2, AfterBase = 4, PreBase = 8, Reph = 16 }
