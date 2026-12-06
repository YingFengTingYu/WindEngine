namespace WindEngine;

internal sealed partial class StbFontRun
{
    private static readonly string[] UseInitial = ["locl", "ccmp", "nukt", "akhn"];
    private static readonly string[] UseBasic = ["rkrf", "abvf", "blwf", "half", "pstf", "vatu", "cjct"];
    private static readonly string[] UseJoining = ["isol", "init", "medi", "fina"];
    private enum UseSyllablePart : byte
    {
        Symbol, Space, Base, Placeholder, Ignorable, NonJoiner, Nukta, Subjoined, Halant, InvisibleStacker,
        MedialBelow, MedialRight, VowelLeft, VowelAbove, VowelBelow, VowelRight, SignAbove, SignRight, FinalAbove, SymbolModifier
    }

    private static UseSyllablePart UseCommonCategory(int scalar) => scalar switch
    {
        0x0020 => UseSyllablePart.Space,
        0x034f or 0x200d or >= 0xfe00 and <= 0xfe0f or >= 0xe0100 and <= 0xe01ef => UseSyllablePart.Ignorable,
        0x200c => UseSyllablePart.NonJoiner,
        0x25cc => UseSyllablePart.Base,
        _ => UseSyllablePart.Symbol
    };

    private static UseSyllablePart JavaneseCategory(int scalar) => scalar switch
    {
        0x002d or 0x00a0 or 0x2011 => UseSyllablePart.Placeholder,
        >= 0xa984 and <= 0xa9b2 or >= 0xa9d0 and <= 0xa9d9 => UseSyllablePart.Base,
        0xa9b3 => UseSyllablePart.Nukta,
        0xa9c0 => UseSyllablePart.Halant,
        0xa9bd or 0xa9bf => UseSyllablePart.MedialBelow,
        0xa9be => UseSyllablePart.MedialRight,
        0xa9ba or 0xa9bb => UseSyllablePart.VowelLeft,
        0xa9b6 or 0xa9b7 or 0xa9bc => UseSyllablePart.VowelAbove,
        0xa9b8 or 0xa9b9 => UseSyllablePart.VowelBelow,
        0xa9b4 or 0xa9b5 => UseSyllablePart.VowelRight,
        0xa980 or 0xa981 => UseSyllablePart.SignAbove,
        0xa983 => UseSyllablePart.SignRight,
        0xa982 => UseSyllablePart.FinalAbove,
        _ => UseCommonCategory(scalar)
    };

    private static UseSyllablePart BalineseCategory(int scalar) => scalar switch
    {
        0x0020 => UseSyllablePart.Symbol,
        0x002d or 0x00a0 or 0x2010 or 0x2011 => UseSyllablePart.Placeholder,
        >= 0x1b05 and <= 0x1b33 or >= 0x1b45 and <= 0x1b4c or >= 0x1b50 and <= 0x1b59 => UseSyllablePart.Base,
        0x1b34 => UseSyllablePart.Nukta,
        0x1b44 => UseSyllablePart.Halant,
        >= 0x1b3e and <= 0x1b41 => UseSyllablePart.VowelLeft,
        0x1b36 or 0x1b37 or 0x1b3c or 0x1b3d or 0x1b42 or 0x1b43 => UseSyllablePart.VowelAbove,
        >= 0x1b38 and <= 0x1b3b => UseSyllablePart.VowelBelow,
        0x1b35 => UseSyllablePart.VowelRight,
        >= 0x1b00 and <= 0x1b02 => UseSyllablePart.SignAbove,
        0x1b04 => UseSyllablePart.SignRight,
        0x1b03 => UseSyllablePart.FinalAbove,
        >= 0x1b6b and <= 0x1b73 => UseSyllablePart.SymbolModifier,
        _ => UseCommonCategory(scalar)
    };

    private static UseSyllablePart SundaneseCategory(int scalar) => scalar switch
    {
        0x0020 => UseSyllablePart.Symbol,
        0x002d or 0x00a0 or 0x2010 or 0x2011 => UseSyllablePart.Placeholder,
        >= 0x1b83 and <= 0x1ba0 or >= 0x1bae and <= 0x1bbf => UseSyllablePart.Base,
        0x1ba1 or 0x1ba2 or 0x1ba3 or 0x1bac or 0x1bad => UseSyllablePart.Subjoined,
        0x1bab => UseSyllablePart.InvisibleStacker,
        0x1ba6 => UseSyllablePart.VowelLeft,
        0x1ba4 or 0x1ba8 or 0x1ba9 => UseSyllablePart.VowelAbove,
        0x1ba5 => UseSyllablePart.VowelBelow,
        0x1ba7 or 0x1baa => UseSyllablePart.VowelRight, // The visible pamaaeh belongs to the vowel sequence.
        0x1b80 => UseSyllablePart.SignAbove,
        0x1b82 => UseSyllablePart.SignRight,
        0x1b81 => UseSyllablePart.FinalAbove,
        _ => UseCommonCategory(scalar)
    };

    private static bool IsUseStacker(UseSyllablePart part) => part is UseSyllablePart.Halant or UseSyllablePart.InvisibleStacker;

    private static (int First, int Second) BalineseVowelParts(int scalar) => scalar switch
    {
        0x1b3b => (0x1b3a, 0x1b35),
        0x1b3d => (0x1b3c, 0x1b35),
        0x1b40 => (0x1b3e, 0x1b35),
        0x1b41 => (0x1b3f, 0x1b35),
        0x1b43 => (0x1b42, 0x1b35),
        _ => default
    };

    private static List<bool> FindUseSyllables(List<ShapedGlyph> glyphs, Func<int, UseSyllablePart> category)
    {
        var indices = new int[glyphs.Count];
        int first = glyphs.Count;
        bool nextIsMark = false;
        for (int i = glyphs.Count - 1; i >= 0; i--)
        {
            var part = category(glyphs[i].Scalar);
            if (part == UseSyllablePart.Ignorable) continue;
            if (part != UseSyllablePart.NonJoiner || !nextIsMark) indices[--first] = i;
            nextIsMark = UnicodeTextData.Category(glyphs[i].Scalar) is 1 or 2;
        }
        var broken = new List<bool> { false };
        UseSyllablePart At(int i) => i < indices.Length ? category(glyphs[indices[i]].Scalar) : UseSyllablePart.Space;
        int previous = -1;
        for (int start = first; start < indices.Length;)
        {
            var initial = At(start);
            bool baseGlyph = initial is UseSyllablePart.Base or UseSyllablePart.Placeholder;
            bool symbol = initial == UseSyllablePart.Symbol;
            bool nonJoiner = initial == UseSyllablePart.NonJoiner;
            int end = start + (baseGlyph || symbol || nonJoiner ? 1 : 0);
            if ((symbol || initial == UseSyllablePart.SymbolModifier) && At(end) == UseSyllablePart.SymbolModifier)
            {
                do { end++; } while (At(end) == UseSyllablePart.SymbolModifier);
            }
            else if (initial != UseSyllablePart.Space && !nonJoiner)
            {
                while (At(end) == UseSyllablePart.Nukta) end++;
                while (At(end) == UseSyllablePart.Subjoined || IsUseStacker(At(end)) && At(end + 1) == UseSyllablePart.Base)
                {
                    end += At(end) == UseSyllablePart.Subjoined ? 1 : 2;
                    while (At(end) == UseSyllablePart.Nukta) end++;
                }
                // A stacker without a following base terminates the cluster before vowels and signs.
                if (At(end) == UseSyllablePart.InvisibleStacker) end++;
                else
                {
                    if (At(end) == UseSyllablePart.MedialBelow) end++;
                    if (At(end) == UseSyllablePart.MedialRight) end++;
                    if (At(end) == UseSyllablePart.Halant) end++;
                    else
                        for (var vowel = UseSyllablePart.VowelLeft; vowel <= UseSyllablePart.VowelRight; vowel++)
                            while (At(end) == vowel) end++;
                    while (At(end) == UseSyllablePart.SignAbove) end++;
                    while (At(end) == UseSyllablePart.SignRight) end++;
                    while (At(end) == UseSyllablePart.FinalAbove) end++;
                }
            }
            bool missingBase = !baseGlyph && !symbol && end > start;
            int syllable = broken.Count;
            broken.Add(missingBase);
            end = Math.Max(end, start + 1);
            if (!nonJoiner && (baseGlyph || symbol || missingBase) && At(end) == UseSyllablePart.NonJoiner) end++;
            int from = indices[start], to = end < indices.Length ? indices[end] : glyphs.Count;
            bool joins = initial == UseSyllablePart.Base || missingBase && !nonJoiner;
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
                glyph.RephCandidate = i - from < 3;
                glyph.ShapingForm = form;
                hasNonJoiner |= glyph.Scalar == 0x200c;
            }
            previous = joins && !hasNonJoiner ? from : -1;
            start = end;
        }
        return broken;
    }

    private Dictionary<int, (int Start, int End)> ShapeUse(List<ShapedGlyph> glyphs, StbFontFace face, string script, string language,
        bool? horizontalRtl, TextFeatureSlice ranges, Func<int, UseSyllablePart> category)
    {
        var broken = FindUseSyllables(glyphs, category);
        var shaper = new OpenTypeShaper(face.Tables, script, language, false, glyphs, Features, ranges: ranges) { WithinSyllable = true };
        StartSubstitution(shaper, script, horizontalRtl, deferLocalization: true);
        shaper.ApplyMaskedStage(UseInitial);
        shaper.RecordSubstitutions = true;
        shaper.Apply("rphf", static glyph => glyph.RephCandidate, constrainInput: true);
        RecordUseForm(glyphs, IndicSyllablePosition.Reph);
        shaper.Apply("pref");
        RecordUseForm(glyphs, IndicSyllablePosition.Left);
        shaper.RecordSubstitutions = false;
        shaper.ApplyMaskedStage(UseBasic);

        var result = new List<ShapedGlyph>(glyphs.Count);
        int dottedCircle = face.FindGlyph(0x25cc);
        UseSyllablePart At(int i) => category(result[i].Scalar);
        bool Stacker(int i) => IsUseStacker(At(i)) && result[i].ComponentCount == 1;
        for (int start = 0; start < glyphs.Count;)
        {
            int end = FindSyllableGlyphEnd(glyphs, start);
            var first = glyphs[start];
            int front = result.Count, next = start;
            bool hasReph = first.IndicSyllablePosition == IndicSyllablePosition.Reph;
            if (hasReph) result.Add(glyphs[next++]);
            if (broken[first.Syllable] && dottedCircle != 0)
                result.Add(new(dottedCircle, 0x25cc, first.Start, first.End) { Syllable = first.Syllable, ShapingForm = first.ShapingForm });
            while (next < end) result.Add(glyphs[next++]);
            if (hasReph)
            {
                int afterBase = front + 1;
                while (afterBase < result.Count && !Stacker(afterBase) && At(afterBase) < UseSyllablePart.MedialBelow) afterBase++;
                MoveGlyphInSyllable(result, front, afterBase - 1);
            }
            for (int i = front; i < result.Count; i++)
            {
                if (Stacker(i)) front = i + 1;
                else if ((At(i) == UseSyllablePart.VowelLeft || result[i].IndicSyllablePosition == IndicSyllablePosition.Left) &&
                    result[i].ExpansionIndex == 0 && i > front)
                    MoveGlyphInSyllable(result, i, front);
            }
            start = end;
        }
        glyphs.Clear();
        glyphs.AddRange(result);
        shaper.WithinSyllable = false;
        shaper.ApplyMaskedStage(UseJoining);
        shaper.ApplyPresentation(IndicForms, CommonFeatures);
        return MergeIndicEditingRanges(glyphs, face, null);
    }

    private static void RecordUseForm(List<ShapedGlyph> glyphs, IndicSyllablePosition position)
    {
        int marked = -1;
        foreach (var glyph in glyphs)
        {
            if (glyph.Substituted && glyph.Syllable != marked)
            {
                glyph.IndicSyllablePosition = position;
                marked = glyph.Syllable;
            }
            glyph.Substituted = false;
        }
    }
}
