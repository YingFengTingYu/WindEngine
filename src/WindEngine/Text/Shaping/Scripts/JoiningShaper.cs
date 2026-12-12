using WindEngine.Text.Shaping.OpenType;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Shaping.Scripts;

internal static class JoiningShaper
{
    internal static void Apply(List<ShapedGlyph> glyphs, string script, OpenTypeShaper gsub)
    {
        int previous = -1;
        for (int i = 0; i < glyphs.Count; i++)
        {
            var joining = UnicodeTextData.Joining(glyphs[i].Scalar);
            if (joining == JoiningType.T) continue;
            if (joining == JoiningType.U) { previous = -1; continue; }
            bool connects = previous >= 0 && (joining is JoiningType.D or JoiningType.R or JoiningType.C) &&
                (UnicodeTextData.Joining(glyphs[previous].Scalar) is JoiningType.D or JoiningType.L or JoiningType.C);
            glyphs[i].ShapingForm = connects ? "fina" : "isol";
            if (connects) glyphs[previous].ShapingForm = glyphs[previous].ShapingForm == "fina" ? "medi" : "init";
            else if (script == "syrc" && previous >= 0 && joining is JoiningType.R or JoiningType.D or JoiningType.C)
            {
                var prior = glyphs[previous];
                if (glyphs[i].Scalar == 0x0710)
                    glyphs[i].ShapingForm = prior.Scalar is 0x0715 or 0x0716 or 0x072a or 0x072f ? "fin3" : "fin2";
                if (prior.Scalar == 0x0710)
                    prior.ShapingForm = prior.ShapingForm == "fina" ? "med2" : "isol";
            }
            previous = i;
        }
        if (script == "mong")
            for (int i = 1; i < glyphs.Count; i++)
                if (VariationSelectors.IsMongolianSelector(glyphs[i].Scalar)) glyphs[i].ShapingForm = glyphs[i - 1].ShapingForm;
        if (script is "arab" or "syrc" or "mong")
        {
            gsub.Apply("isol"); gsub.Apply("fina");
            if (script == "syrc") { gsub.Apply("fin2"); gsub.Apply("fin3"); }
            gsub.Apply("medi");
            if (script == "syrc") gsub.Apply("med2");
            gsub.Apply("init");
        }
        else gsub.ApplyJoiningStage();
    }
}
