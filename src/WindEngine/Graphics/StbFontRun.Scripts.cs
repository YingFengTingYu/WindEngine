namespace WindEngine;

internal sealed partial class StbFontRun
{
    private void ShapeSouthAsian(List<ShapedGlyph> glyphs, StbFontFace face, string script, string language, bool? horizontalRtl, TextFeatureSlice ranges)
    {
        for (int i = 0; i < glyphs.Count; i++)
        {
            var g = glyphs[i];
            (int first, int last) = g.Scalar switch
            {
                0x09cb => (0x09c7, 0x09be),
                0x09cc => (0x09c7, 0x09d7),
                0x0e33 => (0x0e4d, 0x0e32),
                _ => default
            };
            if (first == 0) continue;
            var mark = new ShapedGlyph(face.FindGlyph(first), first, g.Start, g.End);
            g.Id = face.FindGlyph(last);
            g.Scalar = last;
            int before = i;
            if (first == 0x0e4d)
                while (before > 0 && glyphs[before - 1].Scalar is >= 0x0e48 and <= 0x0e4b) before--;
            glyphs.Insert(before, mark);
            i++;
        }
        if (script == "thai")
        {
            ApplySubstitution(glyphs, face.Tables, script, language, horizontalRtl, ranges);
            return;
        }

        // A Myanmar virama can link two Unicode graphemes into one shaping syllable.
        var result = new List<ShapedGlyph>(glyphs.Count);
        for (int start = 0; start < glyphs.Count;)
        {
            int end = start + 1;
            while (end < glyphs.Count && (glyphs[end].Start == glyphs[end - 1].Start ||
                glyphs[end - 1].Scalar is 0x1039 or 0x09cd ||
                (script == "mym2" && glyphs[end].Scalar is >= 0x102b and <= 0x103e))) end++;
            var syllable = glyphs.GetRange(start, end - start);
            var shaper = new OpenTypeShaper(face.Tables, script, language, false, syllable, Features, ranges: ranges);
            StartSubstitution(shaper, script, horizontalRtl);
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
                foreach (string feature in IndicFeatures) shaper.Apply(feature);
                if (reph && syllable[0].Id != initialId)
                {
                    var ra = syllable[0];
                    syllable.RemoveAt(0);
                    int at = syllable.FindIndex(g => g.Scalar is >= 0x0981 and <= 0x0983);
                    syllable.Insert(at < 0 ? syllable.Count : at, ra);
                }
                MoveToFront(syllable, s => s is 0x09bf or 0x09c7 or 0x09c8);
            }
            foreach (string feature in IndicForms) shaper.Apply(feature);
            foreach (string feature in CommonFeatures) shaper.Apply(feature);
            shaper.ApplyRequested();
            result.AddRange(syllable);
            start = end;
        }
        glyphs.Clear();
        glyphs.AddRange(result);
    }

    private static readonly string[] MyanmarFeatures = ["rphf", "pref", "blwf", "pstf"];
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
