using WindEngine.Fonts;
using WindEngine.Text.Shaping.OpenType;

namespace WindEngine.Text.Shaping.Scripts;

internal static class KannadaShaper
{
    private const int KannadaRa = 0x0cb0;
    private const int KannadaVirama = 0x0ccd;
    private static readonly string[] KannadaCommon = ["rlig", "rclt", "calt", "clig"];
    private static readonly string[] KannadaUseBasic = ["rkrf", "abvf", "blwf", "half", "pstf", "vatu", "cjct"];

    private enum KannadaPart : byte
    {
        Other, Consonant, Ra, VowelLetter, Placeholder, DottedCircle, Stacker, Sign, Symbol, Virama,
        Nukta, Joiner, NonJoiner, BeforeSubjoinedVowel, AfterSubjoinedVowel
    }

    private static KannadaPart KannadaCategory(int scalar) => scalar switch
    {
        KannadaRa => KannadaPart.Ra,
        >= 0x0c95 and <= 0x0ca8 or >= 0x0caa and <= 0x0cb3 or >= 0x0cb5 and <= 0x0cb9 or 0x0cdd or 0x0cde => KannadaPart.Consonant,
        >= 0x0c85 and <= 0x0c8c or >= 0x0c8e and <= 0x0c90 or >= 0x0c92 and <= 0x0c94 or 0x0ce0 or 0x0ce1 => KannadaPart.VowelLetter,
        0x0c80 or >= 0x0ce6 and <= 0x0cef or 0x00a0 or 0x2015 or 0x2022 or >= 0x25fb and <= 0x25fe => KannadaPart.Placeholder,
        0x25cc => KannadaPart.DottedCircle,
        0x0cf1 or 0x0cf2 => KannadaPart.Stacker,
        0x0c81 or 0x0c82 or 0x0c83 or 0x0cf3 => KannadaPart.Sign,
        0x0cbd => KannadaPart.Symbol,
        KannadaVirama => KannadaPart.Virama,
        0x0cbc => KannadaPart.Nukta,
        0x200d => KannadaPart.Joiner,
        0x200c => KannadaPart.NonJoiner,
        >= 0x0cbe and <= 0x0cc2 or 0x0cc6 or 0x0ccc or 0x0ce2 or 0x0ce3 => KannadaPart.BeforeSubjoinedVowel,
        0x0cc3 or 0x0cc4 or 0x0cc7 or 0x0cc8 or 0x0cca or 0x0ccb or 0x0cd5 or 0x0cd6 => KannadaPart.AfterSubjoinedVowel,
        _ => KannadaPart.Other
    };

    private static bool KannadaJoiner(KannadaPart part) => part is KannadaPart.Joiner or KannadaPart.NonJoiner;
    private static bool KannadaVowel(KannadaPart part) => part is KannadaPart.BeforeSubjoinedVowel or KannadaPart.AfterSubjoinedVowel;
    private static bool KannadaConsonant(KannadaPart part) => part is KannadaPart.Consonant or KannadaPart.Ra;
    private static bool KannadaBase(KannadaPart part) => KannadaConsonant(part) ||
        part is KannadaPart.VowelLetter or KannadaPart.Placeholder or KannadaPart.DottedCircle or KannadaPart.Stacker;

    private static void SplitKannadaMatras(List<ShapedGlyph> glyphs, FontFace face)
    {
        List<ShapedGlyph> split = null;
        for (int i = 0; i < glyphs.Count; i++)
        {
            var glyph = glyphs[i];
            (int first, int second, int third) = glyph.Scalar switch
            {
                0x0cc0 => (0x0cbf, 0x0cd5, 0),
                0x0cc7 => (0x0cc6, 0x0cd5, 0),
                0x0cc8 => (0x0cc6, 0x0cd6, 0),
                0x0cca => (0x0cc6, 0x0cc2, 0),
                0x0ccb => (0x0cc6, 0x0cc2, 0x0cd5),
                _ => default
            };
            if (first != 0)
            {
                int firstId = face.FindGlyph(first), secondId = face.FindGlyph(second), thirdId = third == 0 ? 0 : face.FindGlyph(third);
                if (thirdId != 0 && (firstId == 0 || secondId == 0))
                {
                    first = 0x0cca;
                    firstId = face.FindGlyph(first);
                    (second, secondId, third) = (third, thirdId, 0);
                }
                if (firstId != 0 && secondId != 0 && (third == 0 || thirdId != 0))
                {
                    split ??= glyphs.GetRange(0, i);
                    glyph.Id = firstId;
                    glyph.Scalar = first;
                    split.Add(glyph);
                    split.Add(new(secondId, second, glyph.Start, glyph.End));
                    if (third != 0) split.Add(new(thirdId, third, glyph.Start, glyph.End));
                    continue;
                }
            }
            split?.Add(glyph);
        }
        if (split == null) return;
        glyphs.Clear();
        glyphs.AddRange(split);
    }

    private static int KannadaSyllableEnd(KannadaPart[] parts, int[] afterJoiners, int start, bool use, out bool broken)
    {
        int cursor = start;
        var first = parts[start];
        void Eat(KannadaPart part) { if (parts[cursor] == part) cursor++; }
        void EatNuktas() { Eat(KannadaPart.Nukta); Eat(KannadaPart.Nukta); }

        broken = !KannadaBase(first) && first != KannadaPart.Symbol;
        if (!broken)
        {
            cursor++;
            if (first == KannadaPart.Stacker && (KannadaConsonant(parts[cursor]) || parts[cursor] == KannadaPart.Placeholder)) cursor++;
            if (!use) Eat(KannadaPart.Joiner);
        }
        EatNuktas();

        if (first != KannadaPart.Symbol)
        {
            bool closed = false;
            while (true)
            {
                int virama = KannadaJoiner(parts[cursor]) ? cursor + 1 : cursor;
                if (parts[virama] != KannadaPart.Virama) break;
                cursor = virama + 1;
                closed = true;
                if (parts[cursor] == KannadaPart.NonJoiner) { cursor++; break; }
                if (parts[cursor] == KannadaPart.Joiner) { cursor++; Eat(KannadaPart.Nukta); }
                bool rephBeforeIndependentBase = !use && first == KannadaPart.Ra && virama == start + 1 && cursor == virama + 1 &&
                    parts[cursor] is KannadaPart.VowelLetter or KannadaPart.DottedCircle;
                if (!KannadaConsonant(parts[cursor]) && !rephBeforeIndependentBase) break;
                closed = false;
                cursor++;
                if (!use) Eat(KannadaPart.Joiner);
                EatNuktas();
            }
            if (!closed)
            {
                while (KannadaVowel(parts[afterJoiners[cursor]]))
                {
                    cursor = afterJoiners[cursor] + 1;
                    Eat(KannadaPart.Nukta);
                    Eat(KannadaPart.Virama);
                }
            }
        }
        if (KannadaJoiner(parts[cursor]) && parts[cursor + 1] == KannadaPart.Sign) cursor++;
        if (parts[cursor] == KannadaPart.Sign)
        {
            cursor++;
            Eat(KannadaPart.Sign);
            Eat(KannadaPart.NonJoiner);
        }
        if (cursor > start) return cursor;
        broken = false;
        return start + 1;
    }

    internal static Dictionary<int, (int Start, int End)> ShapeKannada(ScriptOptions options, List<ShapedGlyph> glyphs, FontFace face, string script,
        bool? horizontalRtl, TextFeatureSlice ranges)
    {
        SplitKannadaMatras(glyphs, face);
        bool use = script == "knd3";
        var parts = new KannadaPart[glyphs.Count + 2];
        var afterJoiners = new int[parts.Length];
        afterJoiners[glyphs.Count] = glyphs.Count;
        for (int i = glyphs.Count - 1; i >= 0; i--)
        {
            parts[i] = KannadaCategory(glyphs[i].Scalar);
            afterJoiners[i] = KannadaJoiner(parts[i]) ? afterJoiners[i + 1] : i;
        }
        var brokenSyllables = new List<bool>();
        for (int start = 0; start < glyphs.Count;)
        {
            int end = KannadaSyllableEnd(parts, afterJoiners, start, use, out bool broken);
            for (int i = start; i < end; i++) glyphs[i].Syllable = brokenSyllables.Count;
            brokenSyllables.Add(broken);
            start = end;
        }

        var shaper = new OpenTypeShaper(face.Tables, script, options.Language, false, glyphs, options.Features, ranges: ranges) { WithinSyllable = true };
        SubstitutionPlan.StartSubstitution(shaper, script, horizontalRtl);
        bool legacy = shaper.SelectedScript == "knda";
        int circle = face.FindGlyph(0x25cc), virama = face.FindGlyph(KannadaVirama);
        var consonantPositions = new Dictionary<int, KannadaPosition>();
        if (use) ShapeKannadaUse(glyphs, shaper);
        else
        {
            for (int start = 0; start < glyphs.Count;)
            {
                InsertKannadaCircle(glyphs, start, circle, brokenSyllables);
                int end = IndicShaper.IndicGlyphSyllableEnd(glyphs, start);
                if (end - start > 1) ReorderKannada(glyphs, start, end, shaper, legacy, virama, consonantPositions);
                start = end;
            }
            foreach (string feature in SubstitutionPlan.IndicFeatures)
            {
                var form = feature switch
                {
                    "rphf" => KannadaForm.Reph,
                    "pref" => KannadaForm.PreBase,
                    "half" => KannadaForm.Half,
                    "blwf" or "abvf" or "pstf" => KannadaForm.PostBase,
                    _ => KannadaForm.None
                };
                if (form == KannadaForm.None) shaper.Apply(feature);
                else shaper.Apply(feature, g => (g.KannadaForm & form) != 0, constrainInput: true);
            }
        }

        Dictionary<int, (int Start, int End)> reordered = null;
        for (int start = 0; start < glyphs.Count;)
        {
            if (use) InsertKannadaCircle(glyphs, start, circle, brokenSyllables);
            int end = IndicShaper.IndicGlyphSyllableEnd(glyphs, start);
            if (use) FinishKannadaUse(glyphs, start, end);
            else FinishKannada(glyphs, start, end);
            for (int i = start + 1; i < end; i++)
            {
                var previous = glyphs[i - 1];
                var current = glyphs[i];
                if (previous.End <= current.Start ||
                    previous.Start == current.Start && previous.End == current.End) continue;
                var syllable = glyphs.GetRange(start, end - start);
                (reordered ??= [])[glyphs[start].Syllable] = (syllable.Min(g => g.Start), syllable.Max(g => g.End));
                break;
            }
            start = end;
        }
        if (use) shaper.WithinSyllable = false;
        shaper.ApplyPresentation(SubstitutionPlan.IndicForms, KannadaCommon, constrainForms: !use);
        return reordered;
    }

    private static void InsertKannadaCircle(List<ShapedGlyph> glyphs, int start, int circle, List<bool> broken)
    {
        var first = glyphs[start];
        if (circle != 0 && broken[first.Syllable])
            glyphs.Insert(start, new(circle, 0x25cc, first.Start, first.End) { Syllable = first.Syllable });
    }

    private static void ReorderKannada(List<ShapedGlyph> glyphs, int start, int end, OpenTypeShaper shaper,
        bool legacy, int virama, Dictionary<int, KannadaPosition> consonantPositions)
    {
        if (end - start >= 3 && glyphs[start].Scalar == KannadaRa &&
            glyphs[start + 1].Scalar == KannadaVirama && glyphs[start + 2].Scalar == 0x200d)
            (glyphs[start + 1], glyphs[start + 2]) = (glyphs[start + 2], glyphs[start + 1]);

        bool Subjoined(string feature, int id) => shaper.WouldSubstitute(feature, virama, id, zeroContext: !legacy) ||
            shaper.WouldSubstitute(feature, id, virama, zeroContext: !legacy);
        bool reph = end - start >= 3 && glyphs[start].Scalar == KannadaRa && glyphs[start + 1].Scalar == KannadaVirama &&
            !KannadaJoiner(KannadaCategory(glyphs[start + 2].Scalar)) &&
            shaper.WouldSubstitute("rphf", glyphs[start].Id, glyphs[start + 1].Id, zeroContext: !legacy);
        int baseIndex = reph ? start : end;
        bool seenBelow = false;
        for (int i = end - 1, limit = reph ? start + 2 : start; i >= limit; i--)
        {
            var glyph = glyphs[i];
            var part = KannadaCategory(glyph.Scalar);
            if (part == KannadaPart.Joiner && i > start && glyphs[i - 1].Scalar == KannadaVirama) break;
            if (!KannadaBase(part)) continue;
            var position = KannadaPosition.Base;
            if (KannadaConsonant(part) && !consonantPositions.TryGetValue(glyph.Id, out position))
            {
                position = Subjoined("blwf", glyph.Id) || Subjoined("vatu", glyph.Id) ? KannadaPosition.BelowBase :
                    Subjoined("pstf", glyph.Id) || Subjoined("pref", glyph.Id) ? KannadaPosition.PostBase : KannadaPosition.Base;
                consonantPositions.Add(glyph.Id, position);
            }
            glyph.KannadaPosition = position;
            baseIndex = i;
            if (position == KannadaPosition.Base || position == KannadaPosition.PostBase && seenBelow) break;
            seenBelow |= position == KannadaPosition.BelowBase;
        }
        reph &= baseIndex != start;

        // The old model places the first post-base virama after the last consonant
        // only when that consonant does not already end in a virama.
        if (legacy && baseIndex < end - 2)
        {
            int first = glyphs.FindIndex(baseIndex + 1, end - baseIndex - 1, g => g.Scalar == KannadaVirama);
            if (first >= 0)
            {
                int last = glyphs.FindLastIndex(end - 1, end - first - 1, g => g.Scalar == KannadaVirama || KannadaBase(KannadaCategory(g.Scalar)));
                if (last > first && glyphs[last].Scalar != KannadaVirama) IndicShaper.MoveIndicGlyph(glyphs, first, last);
            }
        }

        var previous = KannadaPosition.Start;
        for (int i = start; i < end; i++)
        {
            var glyph = glyphs[i];
            var part = KannadaCategory(glyph.Scalar);
            glyph.KannadaPosition = part switch
            {
                _ when reph && i == start => KannadaPosition.Reph,
                _ when i == baseIndex => KannadaPosition.Base,
                KannadaPart.Sign or KannadaPart.Symbol => KannadaPosition.Sign,
                KannadaPart.Nukta or KannadaPart.Virama or KannadaPart.Joiner or KannadaPart.NonJoiner => previous,
                _ when i < baseIndex => KannadaPosition.BeforeBase,
                KannadaPart.BeforeSubjoinedVowel => KannadaPosition.BeforeSubjoined,
                KannadaPart.AfterSubjoinedVowel => KannadaPosition.AfterSubjoined,
                _ when KannadaBase(part) => glyph.KannadaPosition,
                _ => KannadaPosition.End
            };
            if (glyph.KannadaPosition != KannadaPosition.Sign) previous = glyph.KannadaPosition;
        }
        for (int i = baseIndex + 1, prefix = i; i < end; i++)
        {
            var part = KannadaCategory(glyphs[i].Scalar);
            if (KannadaBase(part))
                for (; prefix < i; prefix++)
                    if (glyphs[prefix].KannadaPosition < KannadaPosition.Sign)
                        glyphs[prefix].KannadaPosition = glyphs[i].KannadaPosition;
            if (KannadaBase(part) || KannadaVowel(part)) prefix = i + 1;
        }
        var ordered = glyphs.GetRange(start, end - start).OrderBy(g => g.KannadaPosition).ToArray();
        for (int i = 0; i < ordered.Length; i++) glyphs[start + i] = ordered[i];
        baseIndex = KannadaBaseIndex(glyphs, start, end);
        for (int i = start; i < end; i++)
        {
            var glyph = glyphs[i];
            glyph.KannadaForm = i < baseIndex ? KannadaForm.Half : i > baseIndex ? KannadaForm.PostBase : KannadaForm.None;
            if (glyph.KannadaPosition == KannadaPosition.Reph) glyph.KannadaForm |= KannadaForm.Reph;
        }
        for (int i = baseIndex + 1; i + 1 < end; i++)
        {
            if (!shaper.WouldSubstitute("pref", glyphs[i].Id, glyphs[i + 1].Id, zeroContext: !legacy)) continue;
            glyphs[i].KannadaForm |= KannadaForm.PreBase;
            glyphs[i + 1].KannadaForm |= KannadaForm.PreBase;
            break;
        }
        for (int i = start + 1; i < end; i++)
        {
            if (glyphs[i].Scalar != 0x200c) continue;
            for (int j = i - 1; j >= start; j--)
            {
                glyphs[j].KannadaForm &= ~KannadaForm.Half;
                if (KannadaBase(KannadaCategory(glyphs[j].Scalar))) break;
            }
        }
    }

    private static int KannadaBaseIndex(List<ShapedGlyph> glyphs, int start, int end)
    {
        int index = glyphs.FindIndex(start, end - start, g => g.KannadaPosition == KannadaPosition.Base);
        return index < 0 ? end : index;
    }

    private static bool KannadaExplicitVirama(ShapedGlyph glyph) => glyph.Scalar == KannadaVirama && glyph.ComponentCount == 1;

    private static void FinishKannada(List<ShapedGlyph> glyphs, int start, int end)
    {
        int baseIndex = KannadaBaseIndex(glyphs, start, end);
        ShapedGlyph pref = null;
        for (int i = baseIndex + 1; i < end; i++)
        {
            var glyph = glyphs[i];
            if ((glyph.KannadaForm & KannadaForm.PreBase) == 0) continue;
            if (glyph.ComponentCount > 1) pref = glyph;
            else
            {
                baseIndex = i;
                while (baseIndex < end && KannadaExplicitVirama(glyphs[baseIndex])) baseIndex++;
            }
            break;
        }
        if (glyphs[start].KannadaPosition == KannadaPosition.Reph && glyphs[start].ComponentCount > 1)
        {
            int target = start + 1;
            while (target < baseIndex && !KannadaExplicitVirama(glyphs[target])) target++;
            if (target < baseIndex)
            {
                if (target + 1 < baseIndex && KannadaJoiner(KannadaCategory(glyphs[target + 1].Scalar))) target++;
            }
            else
            {
                target = end - 1;
                while (target > start && glyphs[target].KannadaPosition == KannadaPosition.Sign) target--;
                if (KannadaExplicitVirama(glyphs[target]) && baseIndex + 1 < target &&
                    glyphs.FindIndex(baseIndex + 1, target - baseIndex - 1, g => KannadaVowel(KannadaCategory(g.Scalar))) >= 0)
                    target--;
            }
            IndicShaper.MoveIndicGlyph(glyphs, start, target);
            if (start < baseIndex && baseIndex <= target) baseIndex--;
        }
        if (pref == null || baseIndex == end) return;
        int from = glyphs.IndexOf(pref, start, end - start);
        int before = baseIndex;
        while (before > start && !KannadaExplicitVirama(glyphs[before - 1]) && !KannadaVowel(KannadaCategory(glyphs[before - 1].Scalar))) before--;
        if (before > start && KannadaExplicitVirama(glyphs[before - 1]) && KannadaJoiner(KannadaCategory(glyphs[before].Scalar))) before++;
        if (from > before) IndicShaper.MoveIndicGlyph(glyphs, from, before);
    }

    private static void ShapeKannadaUse(List<ShapedGlyph> glyphs, OpenTypeShaper shaper)
    {
        shaper.ApplyMaskedStage(["nukt", "akhn"]);
        for (int start = 0; start < glyphs.Count;)
        {
            int end = IndicShaper.IndicGlyphSyllableEnd(glyphs, start);
            for (int i = start; i < Math.Min(start + 3, end); i++) glyphs[i].KannadaForm = KannadaForm.Reph;
            start = end;
        }

        // USE records the substitution results before applying the common forms.
        var ids = glyphs.ToDictionary(g => g, g => (g.Id, g.ComponentCount));
        shaper.Apply("rphf", g => (g.KannadaForm & KannadaForm.Reph) != 0, constrainInput: true);
        foreach (var glyph in glyphs)
            if (ids.TryGetValue(glyph, out var previous) && previous != (glyph.Id, glyph.ComponentCount))
                glyph.KannadaPosition = KannadaPosition.Reph;
        ids = glyphs.ToDictionary(g => g, g => (g.Id, g.ComponentCount));
        shaper.Apply("pref");
        foreach (var glyph in glyphs)
            if (ids.TryGetValue(glyph, out var previous) && previous != (glyph.Id, glyph.ComponentCount))
                glyph.KannadaPosition = KannadaPosition.BeforeBase;
        shaper.ApplyMaskedStage(KannadaUseBasic);
    }

    private static void FinishKannadaUse(List<ShapedGlyph> glyphs, int start, int end)
    {
        if (glyphs[start].KannadaPosition == KannadaPosition.Reph)
        {
            int target = start;
            while (target + 1 < end && !KannadaExplicitVirama(glyphs[target + 1]) &&
                !KannadaVowel(KannadaCategory(glyphs[target + 1].Scalar)) && KannadaCategory(glyphs[target + 1].Scalar) != KannadaPart.Sign)
                target++;
            if (target > start) IndicShaper.MoveIndicGlyph(glyphs, start, target);
        }
        int left = start;
        for (int i = start; i < end; i++)
        {
            var glyph = glyphs[i];
            if (KannadaExplicitVirama(glyph)) left = i + 1;
            else if (glyph.KannadaPosition == KannadaPosition.BeforeBase && i > left) IndicShaper.MoveIndicGlyph(glyphs, i, left);
        }
    }
}
