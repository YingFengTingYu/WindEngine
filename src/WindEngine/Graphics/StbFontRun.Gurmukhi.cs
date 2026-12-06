namespace WindEngine;

internal sealed partial class StbFontRun
{
    private static IndicPart GurmukhiCategory(int scalar) => scalar switch
    {
        >= 0x0a15 and <= 0x0a28 or >= 0x0a2a and <= 0x0a30 or 0x0a32 or 0x0a33 or 0x0a35 or 0x0a36 or
        0x0a38 or 0x0a39 or >= 0x0a59 and <= 0x0a5c or 0x0a5e or 0x0a72 or 0x0a73 => IndicPart.Consonant,
        >= 0x0a05 and <= 0x0a0a or 0x0a0f or 0x0a10 or 0x0a13 or 0x0a14 => IndicPart.VowelLetter,
        >= 0x0a66 and <= 0x0a6f => IndicPart.Placeholder,
        0x0a4d => IndicPart.Virama,
        0x0a3c => IndicPart.Nukta,
        0x0a75 => IndicPart.Medial,
        0x0a3f => IndicPart.LeftVowel,
        0x0a40 => IndicPart.PostVowel,
        0x0a51 => IndicPart.Udaat,
        0x0a3e or 0x0a41 or 0x0a42 or 0x0a47 or 0x0a48 or 0x0a4b or 0x0a4c => IndicPart.Vowel,
        >= 0x0a01 and <= 0x0a03 or 0x0a70 or 0x0a71 => IndicPart.Sign,
        _ => CommonIndicCategory(scalar)
    };
}
