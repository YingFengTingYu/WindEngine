namespace WindEngine;

internal sealed partial class StbFontRun
{
    private static IndicPart OdiaCategory(int scalar) => scalar switch
    {
        >= 0x0b15 and <= 0x0b28 or >= 0x0b2a and <= 0x0b2f or 0x0b32 or 0x0b33 or >= 0x0b35 and <= 0x0b39 or
        0x0b5c or 0x0b5d or 0x0b5f or 0x0b71 => IndicPart.Consonant,
        0x0b30 => IndicPart.Ra,
        >= 0x0b05 and <= 0x0b0c or 0x0b0f or 0x0b10 or 0x0b13 or 0x0b14 or 0x0b60 or 0x0b61 => IndicPart.VowelLetter,
        >= 0x0b66 and <= 0x0b6f => IndicPart.Placeholder,
        0x0b3d => IndicPart.Symbol,
        0x0b4d => IndicPart.Virama,
        0x0b3c or 0x0b55 => IndicPart.Nukta,
        0x0b47 => IndicPart.LeftVowel,
        0x0b3f or 0x0b48 or 0x0b53 or 0x0b54 or 0x0b56 => IndicPart.AboveVowel,
        >= 0x0b41 and <= 0x0b44 or 0x0b62 or 0x0b63 => IndicPart.BelowVowel,
        0x0b3e or 0x0b40 or 0x0b4b or 0x0b4c or 0x0b57 => IndicPart.Vowel,
        0x0b01 => IndicPart.AboveSign,
        0x0b02 or 0x0b03 => IndicPart.Sign,
        _ => CommonIndicCategory(scalar)
    };

    private static void ExpandOdiaVowels(List<ShapedGlyph> glyphs, StbFontFace face)
    {
        const int left = 0x0b47;
        int leftGlyph = face.FindGlyph(left);
        if (leftGlyph == 0) return;
        List<ShapedGlyph> expanded = null;
        for (int i = 0; i < glyphs.Count; i++)
        {
            var glyph = glyphs[i];
            int right = glyph.Scalar switch { 0x0b48 => 0x0b56, 0x0b4b => 0x0b3e, 0x0b4c => 0x0b57, _ => 0 };
            int rightGlyph = right == 0 ? 0 : face.FindGlyph(right);
            if (rightGlyph != 0)
            {
                expanded ??= glyphs.GetRange(0, i);
                expanded.Add(new(leftGlyph, left, glyph.Start, glyph.End));
                glyph.Id = rightGlyph;
                glyph.Scalar = right;
            }
            expanded?.Add(glyph);
        }
        if (expanded == null) return;
        glyphs.Clear();
        glyphs.AddRange(expanded);
    }
}
