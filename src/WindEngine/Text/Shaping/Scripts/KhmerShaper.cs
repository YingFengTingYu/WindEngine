using WindEngine.Fonts;
using WindEngine.Text.Shaping.OpenType;

namespace WindEngine.Text.Shaping.Scripts;

internal static class KhmerShaper
{
    internal static readonly string[] KhmerBasic = ["locl", "ccmp", "pref", "blwf", "abvf", "pstf", "cfar"];
    internal static readonly string[] KhmerPresentation = ["pres", "abvs", "blws", "psts"];
    private static readonly string[] KhmerCommon = ["rlig", "rclt", "calt", "clig"];

    private enum KhmerPart { Other, Consonant, Base, Coeng, Joiner, Shifter, Above, Below, Left, Right, AboveSign, FinalSign }

    private static KhmerPart KhmerCategory(int scalar) => scalar switch
    {
        >= 0x1780 and <= 0x17b3 => KhmerPart.Consonant, // Independent vowels can take the same subscripts.
        >= 0x17e0 and <= 0x17e9 or 0x17d9 or 0x25cc or 0xa0 or 0x2015 or 0x2022 or >= 0x25fb and <= 0x25fe => KhmerPart.Base,
        0x17d2 => KhmerPart.Coeng, 0x200c or 0x200d => KhmerPart.Joiner,
        0x17c9 or 0x17ca or 0x17cc => KhmerPart.Shifter,
        >= 0x17b7 and <= 0x17ba or 0x17be => KhmerPart.Above,
        >= 0x17bb and <= 0x17bd => KhmerPart.Below, >= 0x17c1 and <= 0x17c3 => KhmerPart.Left,
        0x17b6 or 0x17bf or 0x17c0 or 0x17c4 or 0x17c5 => KhmerPart.Right,
        0x17c6 or 0x17cb or >= 0x17cd and <= 0x17d1 => KhmerPart.AboveSign,
        0x17c7 or 0x17c8 or 0x17d3 or 0x17dd => KhmerPart.FinalSign,
        _ => KhmerPart.Other
    };

    // A Khmer spelling can contain several Unicode editing graphemes. Malformed
    // sequences start another shaping syllable and receive a dotted circle when available.
    private static int KhmerSyllableEnd(List<ShapedGlyph> glyphs, int[] afterJoiners, int start, out bool broken)
    {
        KhmerPart At(int p) => p < glyphs.Count ? KhmerCategory(glyphs[p].Scalar) : KhmerPart.Other;
        int cursor = start;
        void Eat(KhmerPart part) { if (At(cursor) == part) cursor++; }
        void EatAfterJoiner(KhmerPart part)
        {
            if (At(cursor) == KhmerPart.Joiner && At(cursor + 1) == part) cursor++;
            Eat(part);
        }
        void AboveSigns()
        {
            while (true)
            {
                int sign = afterJoiners[cursor];
                if (At(sign) != KhmerPart.AboveSign) return;
                cursor = sign + 1;
            }
        }

        broken = At(start) is not (KhmerPart.Base or KhmerPart.Consonant);
        if (!broken)
        {
            cursor++;
            if (At(start) == KhmerPart.Consonant) EatAfterJoiner(KhmerPart.Shifter);
        }
        Eat(KhmerPart.Shifter);
        while (At(cursor) == KhmerPart.Coeng && At(cursor + 1) == KhmerPart.Consonant)
        {
            cursor += 2;
            EatAfterJoiner(KhmerPart.Shifter);
        }
        if (At(cursor) == KhmerPart.Coeng) return cursor + 1;
        AboveSigns();
        Eat(KhmerPart.Left); AboveSigns();
        Eat(KhmerPart.Below); AboveSigns();
        EatAfterJoiner(KhmerPart.Above); AboveSigns();
        Eat(KhmerPart.Right); AboveSigns();
        if (At(cursor) == KhmerPart.Coeng && At(cursor + 1) == KhmerPart.Consonant) cursor += 2;
        while (At(cursor) == KhmerPart.FinalSign) cursor++;
        if (cursor > start) return cursor;
        broken = false;
        return cursor + 1;
    }

    internal static Dictionary<int, (int Start, int End)> ShapeKhmer(ScriptOptions options, List<ShapedGlyph> glyphs, FontFace face,
        bool? horizontalRtl, TextFeatureSlice ranges)
    {
        Dictionary<int, (int Start, int End)> reordered = null;
        int dottedCircle = face.FindGlyph(0x25cc);
        var afterJoiners = new int[glyphs.Count + 1];
        afterJoiners[^1] = glyphs.Count;
        for (int i = glyphs.Count - 1; i >= 0; i--)
            afterJoiners[i] = KhmerCategory(glyphs[i].Scalar) == KhmerPart.Joiner ? afterJoiners[i + 1] : i;
        var result = new List<ShapedGlyph>(glyphs.Count);
        for (int sourceStart = 0, syllable = 0; sourceStart < glyphs.Count; syllable++)
        {
            int sourceEnd = KhmerSyllableEnd(glyphs, afterJoiners, sourceStart, out bool broken);
            var source = (glyphs[sourceStart].Start, glyphs[sourceEnd - 1].End);
            int start = result.Count;
            if (broken && dottedCircle != 0)
                result.Add(new(dottedCircle, 0x25cc, glyphs[sourceStart].Start, glyphs[sourceStart].End));
            for (int i = sourceStart; i < sourceEnd; i++) result.Add(glyphs[i]);
            int end = result.Count;
            for (int i = start; i < end; i++)
            {
                result[i].Syllable = syllable;
                result[i].KhmerForm = i == start ? KhmerForm.Base : KhmerForm.PostBase;
            }
            int subscripts = 0;
            for (int i = start + 1; i < end; i++)
            {
                int count;
                if (result[i].Scalar == 0x17d2 && i + 1 < end && ++subscripts <= 2 && result[i + 1].Scalar == 0x179a)
                {
                    count = 2;
                    subscripts = 2;
                    result[i].KhmerForm |= KhmerForm.PreBase;
                    result[i + 1].KhmerForm |= KhmerForm.PreBase;
                    for (int j = i + 2; j < end; j++) result[j].KhmerForm |= KhmerForm.AfterRo;
                }
                else if (KhmerCategory(result[i].Scalar) == KhmerPart.Left) count = 1;
                else continue;

                if (result[start].Start != result[i + count - 1].Start) (reordered ??= [])[syllable] = source;
                var prefix = result.GetRange(i, count);
                result.RemoveRange(i, count);
                result.InsertRange(start, prefix);
            }
            sourceStart = sourceEnd;
        }

        glyphs.Clear();
        glyphs.AddRange(result);
        var shaper = new OpenTypeShaper(face.Tables, "khmr", options.Language, false, glyphs, options.Features, ranges: ranges) { WithinSyllable = true };
        SubstitutionPlan.StartSubstitution(shaper, "khmr", horizontalRtl);
        shaper.ApplyMaskedStage(KhmerBasic);
        shaper.WithinSyllable = false;
        shaper.ApplyPresentation(KhmerPresentation, KhmerCommon);
        return reordered;
    }
}
