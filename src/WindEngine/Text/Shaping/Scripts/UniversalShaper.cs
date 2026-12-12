using WindEngine.Fonts;
using WindEngine.Text.Shaping.OpenType;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Shaping.Scripts;

internal static class UniversalShaper
{
    internal static readonly string[] UseInitial = ["locl", "ccmp", "nukt", "akhn"];
    internal static readonly string[] UseBasic = ["rkrf", "abvf", "blwf", "half", "pstf", "vatu", "cjct"];
    internal static readonly string[] UseJoining = ["isol", "init", "medi", "fina"];
    internal enum UseSyllablePart : byte
    {
        Symbol, Space, Base, Placeholder, Ignorable, NonJoiner, Nukta, NuktaBelow, Subjoined, Halant, InvisibleStacker, Sakot,
        MedialLeft, MedialAbove, MedialBelow, MedialRight, VowelLeft, VowelAbove, VowelBelow, VowelRight, SignAbove, SignBelow, SignRight, FinalAbove, FinalModifierBelow, SymbolModifier
    }

    internal static UseSyllablePart UseCommonCategory(int scalar) => scalar switch
    {
        0x0020 => UseSyllablePart.Space,
        0x034f or 0x200d or >= 0xfe00 and <= 0xfe0f or >= 0xe0100 and <= 0xe01ef => UseSyllablePart.Ignorable,
        0x200c => UseSyllablePart.NonJoiner,
        0x25cc => UseSyllablePart.Base,
        _ => UseSyllablePart.Symbol
    };

    internal static UseSyllablePart JavaneseCategory(int scalar) => scalar switch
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

    internal static UseSyllablePart BalineseCategory(int scalar) => scalar switch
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

    internal static UseSyllablePart SundaneseCategory(int scalar) => scalar switch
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

    internal static UseSyllablePart ChakmaCategory(int scalar) => scalar switch
    {
        0x0020 => UseSyllablePart.Symbol,
        0x002d or 0x00a0 or 0x2010 or 0x2011 => UseSyllablePart.Placeholder,
        >= 0x11103 and <= 0x11126 or >= 0x11136 and <= 0x1113f or 0x11144 or 0x11147 => UseSyllablePart.Base,
        0x11133 => UseSyllablePart.InvisibleStacker,
        0x11134 => UseSyllablePart.Nukta,
        0x1112c => UseSyllablePart.VowelLeft,
        0x1112a or 0x1112b or 0x1112e or 0x1112f or 0x11131 or 0x11132 => UseSyllablePart.VowelAbove,
        >= 0x11127 and <= 0x11129 or 0x1112d or 0x11130 => UseSyllablePart.VowelBelow,
        0x11145 or 0x11146 => UseSyllablePart.VowelRight,
        >= 0x11100 and <= 0x11102 => UseSyllablePart.SignAbove,
        _ => UseCommonCategory(scalar)
    };

    internal static (int First, int Second) ChakmaVowelParts(int scalar) => scalar switch
    {
        0x1112e => (0x11131, 0x11127),
        0x1112f => (0x11132, 0x11127),
        _ => default
    };

    private static UseSyllablePart TaiThamCategory(int scalar) => scalar switch
    {
        0x0020 => UseSyllablePart.Symbol,
        0x002d or 0x00a0 or 0x2010 or 0x2011 => UseSyllablePart.Placeholder,
        >= 0x1a20 and <= 0x1a54 or >= 0x1a80 and <= 0x1a89 or >= 0x1a90 and <= 0x1a99 => UseSyllablePart.Base,
        0x1a55 => UseSyllablePart.MedialLeft,
        0x1a5a => UseSyllablePart.MedialAbove,
        0x1a56 => UseSyllablePart.MedialBelow,
        0x1a57 or >= 0x1a5b and <= 0x1a5e => UseSyllablePart.Subjoined,
        0x1a58 or 0x1a59 => UseSyllablePart.FinalAbove,
        0x1a60 => UseSyllablePart.Sakot,
        >= 0x1a6e and <= 0x1a72 => UseSyllablePart.VowelLeft,
        0x1a62 or >= 0x1a65 and <= 0x1a68 or 0x1a6b or 0x1a73 or 0x1a7a => UseSyllablePart.VowelAbove,
        0x1a69 or 0x1a6a or 0x1a6c => UseSyllablePart.VowelBelow,
        0x1a61 or 0x1a63 or 0x1a64 or 0x1a6d => UseSyllablePart.VowelRight,
        >= 0x1a74 and <= 0x1a79 or 0x1a7b or 0x1a7c => UseSyllablePart.SignAbove,
        0x1a7f => UseSyllablePart.SignBelow,
        _ => UseCommonCategory(scalar)
    };

    private static readonly string[] DefaultLocalization = ["locl", "ccmp"];

    private static int TaiThamCombiningOrder(ShapedGlyph glyph) =>
        glyph.Scalar == 0x1a60 ? 254 : UnicodeTextData.CanonicalCombiningClass(glyph.Scalar);

    internal static Dictionary<int, (int Start, int End)> ShapeTaiTham(ScriptOptions options, List<ShapedGlyph> glyphs, FontFace face,
        bool? horizontalRtl, TextFeatureSlice ranges)
    {
        var shaper = new OpenTypeShaper(face.Tables, "lana", options.Language, false, glyphs, options.Features, ranges: ranges);
        if (shaper.SelectedScript == "lana")
            return ShapeUse(options, glyphs, face, "lana", horizontalRtl, ranges, TaiThamCategory, TaiThamCombiningOrder, shaper);

        // Tai Tham sakot follows the tone marks even when the font uses DFLT lookups.
        ReorderUseMarks(glyphs, TaiThamCombiningOrder);
        bool hasTransparentCgj = MarkTransparentCgj(glyphs, TaiThamCombiningOrder);
        shaper.ContextualJoinerGlyph = face.FindGlyph(0x200d);
        shaper.ContextualNonJoinerGlyph = face.FindGlyph(0x200c);
        shaper.TransparentCgjGlyph = hasTransparentCgj ? face.FindGlyph(0x034f) : null;
        shaper.AutomaticJoinerInputs = glyphs.Any(static glyph => glyph.Scalar == 0x200d);
        SubstitutionPlan.StartSubstitution(shaper, "lana", horizontalRtl, deferLocalization: true);
        shaper.ApplyPresentation(DefaultLocalization, SubstitutionPlan.CommonFeatures);
        return null;
    }

    internal static UseSyllablePart GranthaCategory(int scalar) => scalar switch
    {
        0x0020 => UseSyllablePart.Symbol,
        0x002d or 0x00a0 or 0x2010 or 0x2011 => UseSyllablePart.Placeholder,
        >= 0x0be6 and <= 0x0bef or >= 0x11305 and <= 0x1130c or 0x1130f or 0x11310 or
            >= 0x11313 and <= 0x11328 or >= 0x1132a and <= 0x11330 or 0x11332 or 0x11333 or
            >= 0x11335 and <= 0x11339 or 0x1133d or >= 0x1135e and <= 0x11361 => UseSyllablePart.Base,
        0x1133b or 0x1133c => UseSyllablePart.NuktaBelow,
        0x1134d => UseSyllablePart.Halant,
        0x11347 or 0x11348 or 0x1134b or 0x1134c => UseSyllablePart.VowelLeft,
        0x11340 => UseSyllablePart.VowelAbove,
        0x1133e or 0x1133f or >= 0x11341 and <= 0x11344 or 0x11357 or 0x11362 or 0x11363 => UseSyllablePart.VowelRight,
        >= 0x11300 and <= 0x11303 or >= 0x11366 and <= 0x1136c or >= 0x11370 and <= 0x11374 => UseSyllablePart.SignAbove,
        _ => VedicUseCategory(scalar)
    };

    private static UseSyllablePart VedicUseCategory(int scalar) => scalar switch
    {
        0x0951 or >= 0x1cd0 and <= 0x1cd2 or 0x1cda or 0x1cdb or 0x1ce0 or
            0x1cf4 or 0x1cf8 or 0x1cf9 or 0x20f0 => UseSyllablePart.SignAbove,
        0x0952 or >= 0x1cd4 and <= 0x1cd9 or >= 0x1cdc and <= 0x1cdf or >= 0x1ce2 and <= 0x1ce8 or
            0x1ced => UseSyllablePart.SignBelow,
        0x1ce1 or 0x1cf7 => UseSyllablePart.SignRight,
        0x1cfa => UseSyllablePart.Placeholder,
        _ => UseCommonCategory(scalar)
    };

    internal static (int First, int Second) GranthaVowelParts(int scalar) => scalar switch
    {
        0x1134b => (0x11347, 0x1133e),
        0x1134c => (0x11347, 0x11357),
        _ => default
    };

    // Tibetan USE categories from the Unicode 18 Indic syllabic and positional data with USE overrides.
    internal static UseSyllablePart TibetanCategory(int scalar) => scalar switch
    {
        0x0020 => UseSyllablePart.Symbol,
        0x002d or 0x00a0 or 0x2010 or 0x2011 => UseSyllablePart.Placeholder,
        0x0f00 or 0x0f01 or >= 0x0f04 and <= 0x0f06 or >= 0x0f20 and <= 0x0f33 or
            >= 0x0f40 and <= 0x0f47 or >= 0x0f49 and <= 0x0f6b or >= 0x0f88 and <= 0x0f8c => UseSyllablePart.Base,
        >= 0x0f8d and <= 0x0f97 or >= 0x0f99 and <= 0x0fbc => UseSyllablePart.Subjoined,
        0x0f39 => UseSyllablePart.Nukta,
        0x0f71 => UseSyllablePart.NuktaBelow,
        0x0f3f => UseSyllablePart.VowelLeft,
        0x0f73 or 0x0f74 or >= 0x0f76 and <= 0x0f79 or 0x0f81 => UseSyllablePart.VowelAbove,
        0x0f18 or 0x0f19 or 0x0f72 or 0x0f75 or >= 0x0f7a and <= 0x0f7d or 0x0f80 or 0x0f84 => UseSyllablePart.VowelBelow,
        0x0f3e => UseSyllablePart.VowelRight,
        0x0f7e or 0x0f82 or 0x0f83 or 0x0f86 or 0x0f87 => UseSyllablePart.SignAbove,
        0x0f35 or 0x0f37 or 0x0fc6 => UseSyllablePart.FinalModifierBelow,
        _ => UseCommonCategory(scalar)
    };

    internal static int TibetanCombiningOrder(ShapedGlyph glyph) => glyph.Scalar switch
    {
        0x0f39 => 127, // TSA -PHRU precedes the vowels.
        0x0fc6 => 254, // Padma follows the vowels.
        _ => UnicodeTextData.CanonicalCombiningClass(glyph.Scalar) switch
        {
            130 => 132, // Render U before I in Dzongkha vowel combinations.
            132 => 131,
            var order => order
        }
    };

    private static void ReorderUseMarks(List<ShapedGlyph> glyphs, Func<ShapedGlyph, int> combiningOrder)
    {
        for (int i = 0; i < glyphs.Count;)
        {
            if (combiningOrder(glyphs[i]) == 0) { i++; continue; }
            int start = i, last = 0;
            bool sorted = true;
            while (i < glyphs.Count)
            {
                int order = combiningOrder(glyphs[i]);
                if (order == 0) break;
                sorted &= last <= order;
                last = order;
                i++;
            }
            if (sorted) continue;
            var ordered = glyphs.GetRange(start, i - start).OrderBy(combiningOrder).ToArray();
            for (int j = 0; j < ordered.Length; j++) glyphs[start + j] = ordered[j];
        }
    }

    private static bool MarkTransparentCgj(List<ShapedGlyph> glyphs, Func<ShapedGlyph, int> combiningOrder)
    {
        // CGJ is transparent to GSUB when it leaves the neighboring mark order intact.
        bool hasTransparentCgj = false;
        for (int i = 1; i + 1 < glyphs.Count; i++)
        {
            if (glyphs[i].Scalar != 0x034f) continue;
            int next = combiningOrder(glyphs[i + 1]);
            glyphs[i].TransparentCgj = next == 0 || combiningOrder(glyphs[i - 1]) <= next;
            hasTransparentCgj |= glyphs[i].TransparentCgj;
        }
        return hasTransparentCgj;
    }

    private static bool IsUseStacker(UseSyllablePart part) =>
        part is UseSyllablePart.Halant or UseSyllablePart.InvisibleStacker or UseSyllablePart.Sakot;

    internal static (int First, int Second) BalineseVowelParts(int scalar) => scalar switch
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
        int AfterConsonantModifiers(int i)
        {
            while (At(i) == UseSyllablePart.Nukta) i++;
            while (At(i) == UseSyllablePart.NuktaBelow) i++;
            return i;
        }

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
                end = AfterConsonantModifiers(end);
                while (At(end) == UseSyllablePart.Subjoined || IsUseStacker(At(end)) && At(end + 1) == UseSyllablePart.Base)
                {
                    end += At(end) == UseSyllablePart.Subjoined ? 1 : 2;
                    end = AfterConsonantModifiers(end);
                }
                // A stacker without a following base terminates the cluster before vowels and signs.
                if (At(end) == UseSyllablePart.InvisibleStacker) end++;
                else
                {
                    if (At(end) == UseSyllablePart.MedialLeft) end++;
                    if (At(end) == UseSyllablePart.MedialAbove) end++;
                    if (At(end) == UseSyllablePart.MedialBelow) end++;
                    if (At(end) == UseSyllablePart.MedialRight) end++;
                    if (At(end) == UseSyllablePart.Halant) end++;
                    else
                        for (var vowel = UseSyllablePart.VowelLeft; vowel <= UseSyllablePart.VowelRight; vowel++)
                            while (At(end) == vowel) end++;
                    while (At(end) == UseSyllablePart.SignAbove) end++;
                    while (At(end) == UseSyllablePart.SignBelow) end++;
                    while (At(end) == UseSyllablePart.SignRight) end++;
                    while (At(end) == UseSyllablePart.Sakot && At(end + 1) == UseSyllablePart.Base) end += 2;
                    if (At(end) == UseSyllablePart.Sakot) end++;
                    else
                    {
                        while (At(end) == UseSyllablePart.FinalAbove) end++;
                        while (At(end) == UseSyllablePart.FinalModifierBelow) end++;
                    }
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

    internal static Dictionary<int, (int Start, int End)> ShapeUse(ScriptOptions options, List<ShapedGlyph> glyphs, FontFace face, string script,
        bool? horizontalRtl, TextFeatureSlice ranges, Func<int, UseSyllablePart> category, Func<ShapedGlyph, int> combiningOrder = null,
        OpenTypeShaper shaper = null)
    {
        if (combiningOrder != null) ReorderUseMarks(glyphs, combiningOrder);
        bool hasTransparentCgj = MarkTransparentCgj(glyphs, combiningOrder ?? (static glyph => UnicodeTextData.CanonicalCombiningClass(glyph.Scalar)));
        var broken = FindUseSyllables(glyphs, category);
        shaper ??= new OpenTypeShaper(face.Tables, script, options.Language, false, glyphs, options.Features, ranges: ranges);
        shaper.WithinSyllable = true;
        shaper.ContextualJoinerGlyph = face.FindGlyph(0x200d);
        shaper.ContextualNonJoinerGlyph = face.FindGlyph(0x200c);
        shaper.TransparentCgjGlyph = hasTransparentCgj ? face.FindGlyph(0x034f) : null;
        SubstitutionPlan.StartSubstitution(shaper, script, horizontalRtl, deferLocalization: true);
        shaper.AutomaticJoinerInputs = glyphs.Any(static glyph => glyph.Scalar == 0x200d);
        shaper.ApplyMaskedStage(UseInitial, manualJoinerFeature: "akhn");
        shaper.AutomaticJoinerInputs = false;
        shaper.RecordSubstitutions = true;
        shaper.Apply("rphf", static glyph => glyph.RephCandidate, constrainInput: true);
        RecordUseForm(glyphs, IndicSyllables.IndicSyllablePosition.Reph);
        shaper.Apply("pref");
        RecordUseForm(glyphs, IndicSyllables.IndicSyllablePosition.Left);
        shaper.RecordSubstitutions = false;
        shaper.ApplyMaskedStage(UseBasic);

        var result = new List<ShapedGlyph>(glyphs.Count);
        int dottedCircle = face.FindGlyph(0x25cc);
        UseSyllablePart At(int i) => category(result[i].Scalar);
        bool Halant(int i) => At(i) is UseSyllablePart.Halant or UseSyllablePart.InvisibleStacker && result[i].ComponentCount == 1;
        for (int start = 0; start < glyphs.Count;)
        {
            int end = IndicSyllables.FindSyllableGlyphEnd(glyphs, start);
            var first = glyphs[start];
            int front = result.Count, next = start;
            bool hasReph = first.IndicSyllablePosition == IndicSyllables.IndicSyllablePosition.Reph;
            if (hasReph) result.Add(glyphs[next++]);
            if (broken[first.Syllable] && dottedCircle != 0)
                result.Add(new(dottedCircle, 0x25cc, first.Start, first.End) { Syllable = first.Syllable, ShapingForm = first.ShapingForm });
            while (next < end) result.Add(glyphs[next++]);
            if (hasReph)
            {
                int afterBase = front + 1;
                while (afterBase < result.Count && !Halant(afterBase) && At(afterBase) < UseSyllablePart.MedialLeft) afterBase++;
                IndicSyllables.MoveGlyphInSyllable(result, front, afterBase - 1);
            }
            for (int i = front; i < result.Count; i++)
            {
                if (Halant(i)) front = i + 1;
                else if ((At(i) == UseSyllablePart.VowelLeft || result[i].IndicSyllablePosition == IndicSyllables.IndicSyllablePosition.Left) &&
                    result[i].ExpansionIndex == 0 && i > front)
                    IndicSyllables.MoveGlyphInSyllable(result, i, front);
            }
            start = end;
        }
        glyphs.Clear();
        glyphs.AddRange(result);
        shaper.WithinSyllable = false;
        shaper.ApplyMaskedStage(UseJoining);
        shaper.ApplyPresentation(SubstitutionPlan.IndicForms, SubstitutionPlan.CommonFeatures);
        return SinhalaShaper.MergeIndicEditingRanges(glyphs, face, null);
    }

    private static void RecordUseForm(List<ShapedGlyph> glyphs, IndicSyllables.IndicSyllablePosition position)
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
