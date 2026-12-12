using WindEngine.Fonts;
using WindEngine.Fonts.Rasterization;
using WindEngine.Text.Shaping.OpenType;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Shaping.Scripts;

internal static class HangulShaper
{
    internal static void PrepareHangul(List<ShapedGlyph> glyphs, FontFace face)
    {
        int syllable = -1;
        for (int i = 0; i < glyphs.Count; i++)
        {
            var glyph = glyphs[i];
            var kind = UnicodeTextData.Grapheme(glyph.Scalar);
            if (kind == GraphemeClass.L && i + 1 < glyphs.Count && UnicodeTextData.Grapheme(glyphs[i + 1].Scalar) == GraphemeClass.V)
            {
                syllable = i;
                glyph.ShapingForm = "ljmo";
                glyphs[++i].ShapingForm = "vjmo";
                if (i + 1 < glyphs.Count && UnicodeTextData.Grapheme(glyphs[i + 1].Scalar) == GraphemeClass.T)
                    glyphs[++i].ShapingForm = "tjmo";
            }
            else if (glyph.Scalar is 0x302e or 0x302f)
            {
                bool spacing = face.Tables.Advance(glyph.Id) != 0;
                if (syllable >= 0)
                {
                    if (spacing)
                    {
                        glyphs.RemoveAt(i);
                        glyphs.Insert(syllable, glyph);
                    }
                    else glyph.HangulToneBase = glyphs[syllable];
                }
                else if (face.FindGlyph(0x25cc) is int circle && circle != 0)
                {
                    var placeholder = new ShapedGlyph(circle, 0x25cc, glyph.Start, glyph.End);
                    if (!spacing) glyph.HangulToneBase = placeholder;
                    else if (i > 0 && glyphs[i - 1].Start == glyph.Start) glyph.HangulToneBase = glyphs[i - 1];
                    glyphs.Insert(spacing ? i + 1 : i, placeholder);
                    i++;
                }
                syllable = -1;
            }
            else syllable = kind is GraphemeClass.LV or GraphemeClass.LVT || glyph.Scalar == 0x25cc ? i : -1;
        }
    }

    internal static void PositionHangulTones(List<ShapedGlyph> glyphs, FontFace face, bool vertical)
    {
        foreach (var tone in glyphs)
        {
            var parent = tone.HangulToneBase;
            if (parent == null || tone.AttachedTo != null || !glyphs.Contains(parent)) continue;
            // Fonts without an anchor can center a combining tone on its base's advance.
            var ink = face.GetMetrics(tone.Id, face.Tables["head"].U16(18), GlyphPresentation.Text);
            tone.AttachedTo = parent;
            tone.X += (parent.Advance - ink.Width) / 2 - ink.X;
            if (vertical) tone.X += parent.X; else tone.Y += parent.Y;
            tone.Advance = 0;
        }
    }
}
