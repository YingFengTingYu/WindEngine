using WindEngine.Fonts.OpenType;
using WindEngine.Text.Shaping.OpenType;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Shaping.Scripts;

internal static class SubstitutionPlan
{
    internal static readonly string[] CommonFeatures = ["rlig", "rclt", "calt", "liga", "clig"];
    internal static readonly string[] IndicFeatures = ["nukt", "akhn", "rphf", "rkrf", "pref", "blwf", "half", "abvf", "pstf", "vatu", "cjct"];
    internal static readonly string[] IndicForms = ["pres", "abvs", "blws", "psts", "haln"];
    private static bool UsesJoiningForms(string script) => script is "adlm" or "arab" or "chrs" or "rohg" or "mand"
        or "mani" or "mong" or "nko " or "ougr" or "phag" or "phlp" or "sogd" or "syrc";

    internal static void StartSubstitution(OpenTypeShaper shaper, string script, bool? horizontalRtl, bool deferLocalization = false)
    {
        if (shaper.RequiredFeature is { } tag)
        {
            // Known features keep their script-specific stage and masks. An unlisted required
            // feature must still produce input for the subsequent optional substitutions.
            bool scheduled = tag is "rvrn" or "locl" or "ccmp" or "vert" or "vrt2" || CommonFeatures.Contains(tag) || script switch
            {
                _ when UsesJoiningForms(script) => tag is "isol" or "init" or "medi" or "fina" ||
                    script == "syrc" && tag is "fin2" or "fin3" or "med2",
                "hang" => tag is "ljmo" or "vjmo" or "tjmo",
                "dev2" or "bng2" or "tml2" => IndicFeatures.Contains(tag) || IndicForms.Contains(tag),
                "gur2" or "gur3" or "ory2" or "ory3" => IndicFeatures.Contains(tag) || IndicShaper.IndicPresentation.Contains(tag),
                "knd2" or "knd3" => IndicFeatures.Contains(tag) || IndicForms.Contains(tag),
                "tel2" or "tel3" => IndicFeatures.Contains(tag) || IndicForms.Contains(tag) ||
                    script == "tel3" && UniversalShaper.UseJoining.Contains(tag),
                "bali" or "java" or "sund" or "tibt" or "gran" or "cakm" or "lana" => tag is "rphf" or "pref" || UniversalShaper.UseInitial.Contains(tag) || UniversalShaper.UseBasic.Contains(tag) || UniversalShaper.UseJoining.Contains(tag) || IndicForms.Contains(tag),
                "mym2" => SouthAsianShaper.MyanmarFeatures.Contains(tag) || IndicForms.Contains(tag),
                "khmr" => KhmerShaper.KhmerBasic.Contains(tag) || KhmerShaper.KhmerPresentation.Contains(tag),
                "sinh" => tag is "rphf" or "pref" || SinhalaShaper.SinhalaInitial.Contains(tag) || SinhalaShaper.SinhalaBasic.Contains(tag) || SinhalaShaper.SinhalaJoining.Contains(tag) || IndicForms.Contains(tag),
                "gjr2" or "gjr3" or "mlm2" or "mlm3" => IndicSyllables.IndicSyllableBasic.Contains(tag) || IndicForms.Contains(tag),
                _ => false
            };
            if (!scheduled) shaper.Apply(tag);
        }
        shaper.Apply("rvrn");
        if (horizontalRtl == false) { shaper.Apply("ltra"); shaper.Apply("ltrm"); }
        if (horizontalRtl == true) { shaper.Apply("rtla"); shaper.Apply("rtlm", static glyph => !glyph.UnicodeMirrored); }
        if (deferLocalization || script is "khmr" or "sinh" or "tel2" or "tel3") return;
        shaper.Apply("locl");
        shaper.Apply("ccmp");
    }

    internal static void ApplySubstitution(ScriptOptions options, List<ShapedGlyph> glyphs, OpenTypeTables tables, string script, bool? horizontalRtl = null, TextFeatureSlice ranges = default)
    {
        var gsub = new OpenTypeShaper(tables, script, options.Language, false, glyphs, options.Features, ranges: ranges);
        StartSubstitution(gsub, script, horizontalRtl);
        if (script == "hang") { gsub.Apply("ljmo"); gsub.Apply("vjmo"); gsub.Apply("tjmo"); }
        if (UsesJoiningForms(script))
        {
            JoiningShaper.Apply(glyphs, script, gsub);
        }
        if (script == "dev2")
        {
            foreach (string feature in IndicFeatures) gsub.Apply(feature);
            // Reorder the pre-base vowel within its syllable after half/conjunct substitution.
            for (int i = 1; i < glyphs.Count; i++)
            {
                if (glyphs[i].Scalar != 0x093f) continue;
                int start = i;
                while (start > 0 && glyphs[start - 1].Start == glyphs[i].Start) start--;
                if (start < i) { var vowel = glyphs[i]; glyphs.RemoveAt(i); glyphs.Insert(start, vowel); }
            }
            foreach (string feature in IndicForms) gsub.Apply(feature);
        }
        if (script is "mong" or "syrc") gsub.ApplyJoiningLigatures();
        else
        {
            foreach (string feature in CommonFeatures)
            {
                if (script == "hang" && feature == "calt" && options.Features?.Value("calt") == null)
                    gsub.Apply(feature, glyph => ranges.Value(feature, glyph.Start, 0) != 0 ||
                        UnicodeTextData.Grapheme(glyph.Scalar) is not (GraphemeClass.L or GraphemeClass.V or GraphemeClass.T));
                else gsub.Apply(feature);
            }
        }
        gsub.ApplyRequested();
    }
}
