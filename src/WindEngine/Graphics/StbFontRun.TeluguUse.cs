namespace WindEngine;

internal sealed partial class StbFontRun
{
    private static readonly string[] TeluguUseInitial = ["locl", "ccmp", "nukt", "akhn"];
    private static readonly string[] TeluguUseBasic = ["rkrf", "abvf", "blwf", "half", "pstf", "vatu", "cjct"];
    private static readonly string[] TeluguUseJoining = ["isol", "init", "medi", "fina"];
    private enum TeluguUsePart : byte { Symbol, Space, Base, Placeholder, Ignorable, NonJoiner, Nukta, Halant, VowelAbove, VowelBelow, VowelRight, SignAbove, SignRight }

    private static TeluguUsePart TeluguUseCategory(int scalar) => scalar switch
    {
        0x0020 => TeluguUsePart.Space,
        0x034f or 0x200d or >= 0xfe00 and <= 0xfe0f or >= 0xe0100 and <= 0xe01ef => TeluguUsePart.Ignorable,
        0x200c => TeluguUsePart.NonJoiner,
        0x0c5d => TeluguUsePart.Symbol,
        0x25cc or 0x0c3d or >= 0x0c66 and <= 0x0c6f => TeluguUsePart.Base,
        0x0c41 or 0x0c42 or 0x0c43 or 0x0c44 => TeluguUsePart.VowelRight,
        0x0c56 or 0x0c62 or 0x0c63 => TeluguUsePart.VowelBelow,
        0x0c00 or 0x0c04 => TeluguUsePart.SignAbove,
        _ => TeluguCategory(scalar) switch
        {
            TeluguPart.Consonant or TeluguPart.IndependentVowel => TeluguUsePart.Base,
            TeluguPart.Placeholder => TeluguUsePart.Placeholder,
            TeluguPart.Nukta => TeluguUsePart.Nukta,
            TeluguPart.Halant => TeluguUsePart.Halant,
            TeluguPart.Vowel => TeluguUsePart.VowelAbove,
            TeluguPart.Sign => TeluguUsePart.SignRight,
            TeluguPart.Accent => TeluguUsePart.SignAbove,
            _ => TeluguUsePart.Symbol
        }
    };

    private static List<bool> FindTeluguUseSyllables(List<ShapedGlyph> glyphs)
    {
        var indices = new int[glyphs.Count];
        int first = glyphs.Count;
        bool nextIsMark = false;
        for (int i = glyphs.Count - 1; i >= 0; i--)
        {
            var part = TeluguUseCategory(glyphs[i].Scalar);
            if (part == TeluguUsePart.Ignorable) continue;
            if (part != TeluguUsePart.NonJoiner || !nextIsMark) indices[--first] = i;
            nextIsMark = UnicodeTextData.Category(glyphs[i].Scalar) is 1 or 2;
        }
        var broken = new List<bool> { false };
        TeluguUsePart At(int i) => i < indices.Length ? TeluguUseCategory(glyphs[indices[i]].Scalar) : TeluguUsePart.Space;
        int previous = -1;
        for (int start = first; start < indices.Length;)
        {
            var initial = At(start);
            bool baseGlyph = initial is TeluguUsePart.Base or TeluguUsePart.Placeholder;
            bool symbol = initial == TeluguUsePart.Symbol;
            int end = start + (baseGlyph || symbol ? 1 : 0);
            if (initial is not (TeluguUsePart.Space or TeluguUsePart.NonJoiner))
            {
                while (At(end) == TeluguUsePart.Nukta) end++;
                while (At(end) == TeluguUsePart.Halant && At(end + 1) == TeluguUsePart.Base)
                {
                    end += 2;
                    while (At(end) == TeluguUsePart.Nukta) end++;
                }
                if (At(end) == TeluguUsePart.Halant) end++;
                else
                    for (var vowel = TeluguUsePart.VowelAbove; vowel <= TeluguUsePart.VowelRight; vowel++)
                        while (At(end) == vowel) end++;
                while (At(end) == TeluguUsePart.SignAbove) end++;
                while (At(end) == TeluguUsePart.SignRight) end++;
            }
            bool missingBase = !baseGlyph && !symbol && end > start;
            int syllable = broken.Count;
            broken.Add(missingBase);
            end = Math.Max(end, start + 1);
            if ((baseGlyph || symbol || missingBase) && At(end) == TeluguUsePart.NonJoiner) end++;
            int from = indices[start], to = end < indices.Length ? indices[end] : glyphs.Count;
            bool joins = initial == TeluguUsePart.Base || missingBase;
            string form = null;
            if (joins)
            {
                form = previous < 0 ? "isol" : "fina";
                if (previous >= 0)
                {
                    string before = glyphs[previous].ShapingForm == "fina" ? "medi" : "init";
                    for (int i = previous; i < from; i++) glyphs[i].ShapingForm = before;
                }
            }
            bool hasNonJoiner = false;
            for (int i = from; i < to; i++)
            {
                var glyph = glyphs[i];
                glyph.Syllable = syllable;
                if (i - from < 3) glyph.TeluguForm = TeluguForm.Reph;
                glyph.ShapingForm = form;
                hasNonJoiner |= glyph.Scalar == 0x200c;
            }
            previous = joins && !hasNonJoiner ? from : -1;
            start = end;
        }
        return broken;
    }

    private Dictionary<int, (int Start, int End)> ShapeTeluguUse(List<ShapedGlyph> glyphs, StbFontFace face, string language,
        bool? horizontalRtl, TextFeatureSlice ranges)
    {
        var broken = FindTeluguUseSyllables(glyphs);
        var shaper = new OpenTypeShaper(face.Tables, "tel3", language, false, glyphs, Features, ranges: ranges) { WithinSyllable = true };
        StartSubstitution(shaper, "tel3", horizontalRtl);
        shaper.ApplyMaskedStage(TeluguUseInitial);
        shaper.RecordSubstitutions = true;
        shaper.Apply("rphf", static glyph => (glyph.TeluguForm & TeluguForm.Reph) != 0, constrainInput: true);
        RecordTeluguUseForm(glyphs, TeluguPosition.Reph);
        shaper.Apply("pref");
        RecordTeluguUseForm(glyphs, TeluguPosition.Left);
        shaper.RecordSubstitutions = false;
        shaper.ApplyMaskedStage(TeluguUseBasic);

        var result = new List<ShapedGlyph>(glyphs.Count);
        int dottedCircle = face.FindGlyph(0x25cc);
        TeluguUsePart At(int i) => TeluguUseCategory(result[i].Scalar);
        bool Halant(int i) => At(i) == TeluguUsePart.Halant && result[i].ComponentCount == 1;
        for (int start = 0; start < glyphs.Count;)
        {
            int end = TeluguGlyphSyllableEnd(glyphs, start);
            var first = glyphs[start];
            int front = result.Count, next = start;
            bool hasReph = first.TeluguPosition == TeluguPosition.Reph;
            if (hasReph) result.Add(glyphs[next++]);
            if (broken[first.Syllable] && dottedCircle != 0)
                result.Add(new(dottedCircle, 0x25cc, first.Start, first.End) { Syllable = first.Syllable, ShapingForm = first.ShapingForm });
            while (next < end) result.Add(glyphs[next++]);
            if (hasReph)
            {
                int afterBase = front + 1;
                while (afterBase < result.Count && !Halant(afterBase) && At(afterBase) < TeluguUsePart.VowelAbove) afterBase++;
                MoveTeluguGlyph(result, front, afterBase - 1);
            }
            for (int i = front; i < result.Count; i++)
            {
                if (Halant(i)) front = i + 1;
                else if (result[i].TeluguPosition == TeluguPosition.Left && result[i].ExpansionIndex == 0 && i > front)
                    MoveTeluguGlyph(result, i, front);
            }
            start = end;
        }
        glyphs.Clear();
        glyphs.AddRange(result);
        shaper.WithinSyllable = false;
        shaper.ApplyMaskedStage(TeluguUseJoining);
        shaper.ApplyPresentation(IndicForms, CommonFeatures);
        return MergeIndicEditingRanges(glyphs, face, null);
    }

    private static void RecordTeluguUseForm(List<ShapedGlyph> glyphs, TeluguPosition position)
    {
        int marked = -1;
        foreach (var glyph in glyphs)
        {
            if (glyph.Substituted && glyph.Syllable != marked)
            {
                glyph.TeluguPosition = position;
                marked = glyph.Syllable;
            }
            glyph.Substituted = false;
        }
    }
}
