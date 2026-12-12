using WindEngine.Fonts;
using WindEngine.Text.Shaping.OpenType;

namespace WindEngine.Text.Shaping.Scripts;

internal static class SouthAsianShaper
{
    internal static Dictionary<int, (int Start, int End)> ShapeSouthAsian(ScriptOptions options, List<ShapedGlyph> glyphs, FontFace face, string script, bool? horizontalRtl, TextFeatureSlice ranges)
    {
        List<ShapedGlyph> expanded = null;
        for (int i = 0; i < glyphs.Count; i++)
        {
            var g = glyphs[i];
            (int first, int last) = g.Scalar switch
            {
                0x09cb => (0x09c7, 0x09be),
                0x09cc => (0x09c7, 0x09d7),
                0x0bca => (0x0bc6, 0x0bbe),
                0x0bcb => (0x0bc7, 0x0bbe),
                0x0bcc => (0x0bc6, 0x0bd7),
                0x0e33 => (0x0e4d, 0x0e32),
                0x17be or 0x17bf or 0x17c0 or 0x17c4 or 0x17c5 => (0x17c1, g.Scalar),
                _ => default
            };
            if (first != 0)
            {
                int firstGlyph = face.FindGlyph(first), lastGlyph = face.FindGlyph(last);
                if (firstGlyph != 0 && lastGlyph != 0)
                {
                    expanded ??= glyphs.GetRange(0, i);
                    int before = expanded.Count;
                    if (first == 0x0e4d)
                        while (before > 0 && expanded[before - 1].Scalar is >= 0x0e48 and <= 0x0e4b) before--;
                    expanded.Insert(before, new(firstGlyph, first, g.Start, g.End));
                    g.Id = lastGlyph;
                    g.Scalar = last;
                }
            }
            expanded?.Add(g);
        }
        if (expanded != null)
        {
            glyphs.Clear();
            glyphs.AddRange(expanded);
        }
        if (script == "thai")
        {
            SubstitutionPlan.ApplySubstitution(options, glyphs, face.Tables, script, horizontalRtl, ranges);
            return null;
        }
        if (script == "tml2")
            return ShapeTamil(options, glyphs, face, horizontalRtl, ranges);
        if (script == "khmr")
            return KhmerShaper.ShapeKhmer(options, glyphs, face, horizontalRtl, ranges);

        // A Myanmar virama can link two Unicode graphemes into one shaping syllable.
        var result = new List<ShapedGlyph>(glyphs.Count);
        for (int start = 0; start < glyphs.Count;)
        {
            int end = start + 1;
            while (end < glyphs.Count && (glyphs[end].Start == glyphs[end - 1].Start ||
                glyphs[end - 1].Scalar is 0x1039 or 0x09cd ||
                (script == "mym2" && glyphs[end].Scalar is >= 0x102b and <= 0x103e))) end++;
            var syllable = glyphs.GetRange(start, end - start);
            var shaper = new OpenTypeShaper(face.Tables, script, options.Language, false, syllable, options.Features, ranges: ranges);
            SubstitutionPlan.StartSubstitution(shaper, script, horizontalRtl);
            if (script == "mym2")
            {
                bool kinzi = syllable.Count > 3 && syllable[0].Scalar is 0x1004 or 0x101b or 0x105a &&
                    syllable[1].Scalar == 0x103a && syllable[2].Scalar == 0x1039;
                if (kinzi)
                {
                    var prefix = syllable.GetRange(0, 3);
                    syllable.RemoveRange(0, 3);
                    syllable.InsertRange(1, prefix);
                }
                MoveToFront(syllable, s => s == 0x103c);
                MoveToFront(syllable, s => s == 0x1031);
                foreach (string feature in MyanmarFeatures) shaper.Apply(feature);
            }
            else
            {
                bool reph = syllable.Count > 2 && syllable[0].Scalar == 0x09b0 &&
                    syllable[1].Scalar == 0x09cd && syllable[2].Scalar is not (0x200c or 0x200d);
                int initialId = syllable[0].Id;
                foreach (string feature in SubstitutionPlan.IndicFeatures) shaper.Apply(feature);
                if (reph && syllable[0].Id != initialId)
                {
                    var ra = syllable[0];
                    syllable.RemoveAt(0);
                    int at = syllable.FindIndex(g => g.Scalar is >= 0x0981 and <= 0x0983);
                    syllable.Insert(at < 0 ? syllable.Count : at, ra);
                }
                MoveToFront(syllable, s => s is 0x09bf or 0x09c7 or 0x09c8);
            }
            foreach (string feature in SubstitutionPlan.IndicForms) shaper.Apply(feature);
            foreach (string feature in SubstitutionPlan.CommonFeatures) shaper.Apply(feature);
            shaper.ApplyRequested();
            result.AddRange(syllable);
            start = end;
        }
        glyphs.Clear();
        glyphs.AddRange(result);
        return null;
    }

    internal static readonly string[] MyanmarFeatures = ["rphf", "pref", "blwf", "pstf"];

    private static Dictionary<int, (int Start, int End)> ShapeTamil(ScriptOptions options, List<ShapedGlyph> glyphs, FontFace face, bool? horizontalRtl, TextFeatureSlice ranges)
    {
        // A pulli can connect consonants across Unicode editing-grapheme boundaries.
        int syllable = 0;
        for (int i = 1; i < glyphs.Count; i++)
        {
            if (glyphs[i].Start != glyphs[i - 1].Start &&
                !(glyphs[i - 1].Scalar == 0x0bcd && glyphs[i].Scalar is >= 0x0b95 and <= 0x0bb9)) syllable++;
            glyphs[i].Syllable = syllable;
        }

        var shaper = new OpenTypeShaper(face.Tables, "tml2", options.Language, false, glyphs, options.Features, ranges: ranges) { WithinSyllable = true };
        SubstitutionPlan.StartSubstitution(shaper, "tml2", horizontalRtl);
        Dictionary<int, (int Start, int End)> reordered = null;
        int front = 0;
        for (int i = 0; i < glyphs.Count; i++)
        {
            if (i == 0 || glyphs[i].Syllable != glyphs[i - 1].Syllable) front = i;
            if (glyphs[i].Scalar is < 0x0bc6 or > 0x0bc8) continue;
            int end = i + 1;
            while (end < glyphs.Count && glyphs[end].Syllable == glyphs[i].Syllable && glyphs[end].Scalar is 0x1133b or 0x1133c) end++;
            int length = end - i;
            if (front != i)
            {
                if (glyphs[front].Start != glyphs[i].Start)
                {
                    int last = end;
                    while (last < glyphs.Count && glyphs[last].Syllable == glyphs[i].Syllable) last++;
                    (reordered ??= []).TryAdd(glyphs[i].Syllable, (glyphs[front].Start, glyphs[last - 1].End));
                }
                var marks = glyphs.GetRange(i, length);
                glyphs.RemoveRange(i, length);
                glyphs.InsertRange(front, marks);
            }
            front += length;
            i = end - 1;
        }
        foreach (string feature in SubstitutionPlan.IndicFeatures) shaper.Apply(feature);
        // Contextual alternates can see adjacent syllables. Presentation and requested
        // features share a stage so the font's lookup order governs their interaction.
        shaper.WithinSyllable = false;
        shaper.ApplyPresentation(SubstitutionPlan.IndicForms, SubstitutionPlan.CommonFeatures);
        return reordered;
    }

    private static void MoveToFront(List<ShapedGlyph> glyphs, Predicate<int> match)
    {
        int front = 0;
        for (int i = 0; i < glyphs.Count; i++)
        {
            var g = glyphs[i];
            if (!match(g.Scalar)) continue;
            glyphs.RemoveAt(i);
            glyphs.Insert(front++, g);
        }
    }
}
