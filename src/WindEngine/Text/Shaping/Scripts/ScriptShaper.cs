using WindEngine.Fonts;
using WindEngine.Text.Shaping.OpenType;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Shaping.Scripts;

internal static class ScriptShaper
{
    internal static bool IsHiddenIgnorable(FontFace face, ShapedGlyph glyph) =>
        glyph.ComponentCount == 1 && UnicodeTextData.DefaultIgnorable(glyph.Scalar) &&
        (glyph.Id == 0 || glyph.Id == face.FindGlyph(glyph.Scalar));

    internal static string ResolveScript(FontFace face, string script, bool? horizontalRtl) =>
        !horizontalRtl.HasValue && script == "DFLT" ? "hani" : face.Tables.ShapingScript(script);

    internal static Dictionary<int, (int Start, int End)> ShapeGlyphs(ScriptOptions options, List<ShapedGlyph> glyphs, FontFace face,
        string script, bool? horizontalRtl, TextFeatureSlice ranges)
    {
        if (script == "hang") HangulShaper.PrepareHangul(glyphs, face);
        Dictionary<int, (int Start, int End)> reordered = null;
        if (script == "sinh") reordered = SinhalaShaper.ShapeSinhala(options, glyphs, face, horizontalRtl, ranges);
        else if (script == "bali")
        {
            IndicSyllables.ExpandSplitVowels(glyphs, face, UniversalShaper.BalineseVowelParts);
            reordered = UniversalShaper.ShapeUse(options, glyphs, face, script, horizontalRtl, ranges, UniversalShaper.BalineseCategory);
        }
        else if (script == "cakm")
        {
            IndicSyllables.ExpandSplitVowels(glyphs, face, UniversalShaper.ChakmaVowelParts);
            reordered = UniversalShaper.ShapeUse(options, glyphs, face, script, horizontalRtl, ranges, UniversalShaper.ChakmaCategory);
        }
        else if (script == "gran")
        {
            IndicSyllables.ExpandSplitVowels(glyphs, face, UniversalShaper.GranthaVowelParts);
            reordered = UniversalShaper.ShapeUse(options, glyphs, face, script, horizontalRtl, ranges, UniversalShaper.GranthaCategory);
        }
        else if (script == "tibt")
            reordered = UniversalShaper.ShapeUse(options, glyphs, face, script, horizontalRtl, ranges, UniversalShaper.TibetanCategory, UniversalShaper.TibetanCombiningOrder);
        else if (script == "sund") reordered = UniversalShaper.ShapeUse(options, glyphs, face, script, horizontalRtl, ranges, UniversalShaper.SundaneseCategory);
        else if (script == "java") reordered = UniversalShaper.ShapeUse(options, glyphs, face, script, horizontalRtl, ranges, UniversalShaper.JavaneseCategory);
        else if (script is "gur2" or "gur3" or "ory2" or "ory3") reordered = IndicShaper.ShapeIndicSyllables(options, glyphs, face, script, horizontalRtl, ranges);
        else if (script is "knd2" or "knd3") reordered = KannadaShaper.ShapeKannada(options, glyphs, face, script, horizontalRtl, ranges);
        else if (script is "tel2" or "tel3") reordered = TeluguShaper.ShapeTelugu(options, glyphs, face, script, horizontalRtl, ranges);
        else if (script is "gjr2" or "gjr3") reordered = IndicSyllables.ShapeGujaratiOrMalayalam(options, glyphs, face, script, horizontalRtl, ranges, IndicSyllables.GujaratiRules);
        else if (script is "mlm2" or "mlm3")
        {
            IndicSyllables.ExpandSplitVowels(glyphs, face, MalayalamRuleset.MalayalamVowelParts);
            reordered = IndicSyllables.ShapeGujaratiOrMalayalam(options, glyphs, face, script, horizontalRtl, ranges, IndicSyllables.MalayalamRules);
        }
        else if (script is "bng2" or "mym2" or "thai" or "tml2" or "khmr") reordered = SouthAsianShaper.ShapeSouthAsian(options, glyphs, face, script, horizontalRtl, ranges);
        else if (script == "lana") reordered = UniversalShaper.ShapeTaiTham(options, glyphs, face, horizontalRtl, ranges);
        else SubstitutionPlan.ApplySubstitution(options, glyphs, face.Tables, script, horizontalRtl, ranges);
        if (!horizontalRtl.HasValue)
        {
            foreach (var glyph in glyphs) glyph.BeforeVerticalId = glyph.Id;
            var substitutions = new OpenTypeShaper(face.Tables, script, options.Language, false, glyphs, options.Features, ranges: ranges);
            if (substitutions.RequiredFeature is "vert" or "vrt2") substitutions.Apply(substitutions.RequiredFeature);
            else if (!substitutions.Apply("vrt2")) substitutions.Apply("vert");
        }
        return reordered;
    }
}
