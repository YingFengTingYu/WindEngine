using System.Text;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Shaping;

internal static class VariationSelectors
{
    internal static bool ShapesBoundaryNeutral(int scalar, string script) =>
        scalar is 0x180e or 0x200c or 0x200d or >= 0xe0020 and <= 0xe007f || scalar == 0x2060 && script is "gjr2" or "mlm2";
    internal static bool HasFontVariationSelector(string text)
    {
        foreach (var rune in text.EnumerateRunes())
            if (IsFontVariationSelector(rune.Value)) return true;
        return false;
    }

    internal static bool IsMongolianSelector(int scalar) => scalar is >= 0x180b and <= 0x180d or 0x180f;
    internal static bool IsFontVariationSelector(int scalar) =>
        IsMongolianSelector(scalar) || scalar is >= 0xfe00 and <= 0xfe0f or >= 0xe0100 and <= 0xe01ef;

    // Emoji presentation and Mongolian joining keep their existing shaping
    // and fallback rules. Other selectors can request a specific cmap form.
    internal static bool IsExplicitFontVariantSelector(int scalar) => scalar is >= 0xfe00 and <= 0xfe0d or >= 0xe0100 and <= 0xe01ef;

    internal static bool HasExplicitFontVariant(string text)
    {
        int previous = -1;
        foreach (var rune in text.EnumerateRunes())
        {
            if (previous >= 0 && IsExplicitFontVariantSelector(rune.Value) && !UnicodeTextData.DefaultIgnorable(previous)) return true;
            previous = rune.Value;
        }
        return false;
    }
}
