namespace WindEngine;

internal enum GurmukhiPosition : byte { LeftVowel, BeforeBase, Base, BelowBase, AfterBase, Vowel, Sign }

[Flags]
internal enum GurmukhiForm : byte { None = 0, Half = 1, Below = 2, AfterBase = 4, PreBase = 8 }

internal sealed partial class StbFontRun
{
    private const int GurmukhiVirama = 0x0a4d;
    private static readonly string[] GurmukhiPresentation = ["init", "pres", "abvs", "blws", "psts", "haln"];
    private static readonly string[] GurmukhiCommon = ["rlig", "rclt", "calt", "clig"];
    private enum GurmukhiPart { Other, Consonant, VowelLetter, Placeholder, Virama, Nukta, Medial, Joiner, NonJoiner, LeftVowel, Vowel, PostVowel, Udaat, Sign }

    private static GurmukhiPart GurmukhiCategory(int scalar) => scalar switch
    {
        >= 0x0a15 and <= 0x0a28 or >= 0x0a2a and <= 0x0a30 or 0x0a32 or 0x0a33 or 0x0a35 or 0x0a36 or
        0x0a38 or 0x0a39 or >= 0x0a59 and <= 0x0a5c or 0x0a5e or 0x0a72 or 0x0a73 => GurmukhiPart.Consonant,
        >= 0x0a05 and <= 0x0a0a or 0x0a0f or 0x0a10 or 0x0a13 or 0x0a14 => GurmukhiPart.VowelLetter,
        >= 0x0a66 and <= 0x0a6f or 0x25cc or 0x00a0 or 0x2015 or 0x2022 or >= 0x25fb and <= 0x25fe => GurmukhiPart.Placeholder,
        GurmukhiVirama => GurmukhiPart.Virama,
        0x0a3c => GurmukhiPart.Nukta,
        0x0a75 => GurmukhiPart.Medial,
        0x200d => GurmukhiPart.Joiner,
        0x200c => GurmukhiPart.NonJoiner,
        0x0a3f => GurmukhiPart.LeftVowel,
        0x0a40 => GurmukhiPart.PostVowel,
        0x0a51 => GurmukhiPart.Udaat,
        0x0a3e or 0x0a41 or 0x0a42 or 0x0a47 or 0x0a48 or 0x0a4b or 0x0a4c => GurmukhiPart.Vowel,
        >= 0x0a01 and <= 0x0a03 or 0x0a70 or 0x0a71 => GurmukhiPart.Sign,
        _ => GurmukhiPart.Other
    };

    private static bool GurmukhiJoiner(GurmukhiPart part) => part is GurmukhiPart.Joiner or GurmukhiPart.NonJoiner;
    private static bool GurmukhiVowel(GurmukhiPart part) => part is GurmukhiPart.LeftVowel or GurmukhiPart.Vowel or GurmukhiPart.PostVowel or GurmukhiPart.Udaat;
    private static bool GurmukhiBase(GurmukhiPart part) => part is GurmukhiPart.Consonant or GurmukhiPart.VowelLetter or GurmukhiPart.Placeholder or GurmukhiPart.Medial;

    private static int GurmukhiSyllableEnd(GurmukhiPart[] parts, int[] afterJoiners, int start, out bool broken)
    {
        int cursor = start;
        void Eat(GurmukhiPart part) { if (parts[cursor] == part) cursor++; }
        void EatNuktas() { Eat(GurmukhiPart.Nukta); Eat(GurmukhiPart.Nukta); }

        var first = parts[start];
        broken = first is not (GurmukhiPart.Consonant or GurmukhiPart.VowelLetter or GurmukhiPart.Placeholder);
        if (!broken)
        {
            cursor++;
            if (first == GurmukhiPart.Consonant) Eat(GurmukhiPart.Joiner);
        }
        EatNuktas();
        int afterBase = cursor;

        bool finalVirama = false;
        while (true)
        {
            int virama = GurmukhiJoiner(parts[cursor]) ? cursor + 1 : cursor;
            if (parts[virama] != GurmukhiPart.Virama) break;
            cursor = virama + 1;
            finalVirama = true;
            if (parts[cursor] == GurmukhiPart.NonJoiner) { cursor++; break; }
            if (parts[cursor] == GurmukhiPart.Joiner) { cursor++; Eat(GurmukhiPart.Nukta); }
            if (parts[cursor] != GurmukhiPart.Consonant) break;
            finalVirama = false;
            cursor++;
            Eat(GurmukhiPart.Joiner);
            EatNuktas();
        }

        if (!finalVirama)
        {
            Eat(GurmukhiPart.Medial);
            while (true)
            {
                int vowel = afterJoiners[cursor];
                if (parts[vowel] == GurmukhiPart.Sign && parts[vowel + 1] == GurmukhiPart.PostVowel) vowel++;
                if (!GurmukhiVowel(parts[vowel])) break;
                cursor = vowel + 1;
                Eat(GurmukhiPart.Nukta);
                Eat(GurmukhiPart.Virama);
            }
        }
        if (GurmukhiJoiner(parts[cursor]) && parts[cursor + 1] == GurmukhiPart.Sign) cursor++;
        if (parts[cursor] == GurmukhiPart.Sign)
        {
            cursor++;
            Eat(GurmukhiPart.Sign);
            Eat(GurmukhiPart.NonJoiner);
        }
        if (cursor == afterBase && first == GurmukhiPart.VowelLetter) Eat(GurmukhiPart.Joiner);
        if (cursor != start) return cursor;
        broken = false;
        return start + 1;
    }

    private Dictionary<int, (int Start, int End)> ShapeGurmukhi(List<ShapedGlyph> glyphs, StbFontFace face, string script, string language,
        bool? horizontalRtl, TextFeatureSlice ranges)
    {
        var parts = new GurmukhiPart[glyphs.Count + 1];
        var afterJoiners = new int[parts.Length];
        afterJoiners[^1] = glyphs.Count;
        for (int i = glyphs.Count - 1; i >= 0; i--)
        {
            parts[i] = GurmukhiCategory(glyphs[i].Scalar);
            afterJoiners[i] = GurmukhiJoiner(parts[i]) ? afterJoiners[i + 1] : i;
        }

        var brokenSyllables = new List<bool>();
        for (int start = 0; start < glyphs.Count;)
        {
            int end = GurmukhiSyllableEnd(parts, afterJoiners, start, out bool broken);
            for (int i = start; i < end; i++) glyphs[i].Syllable = brokenSyllables.Count;
            brokenSyllables.Add(broken);
            start = end;
        }

        var shaper = new OpenTypeShaper(face.Tables, script, language, false, glyphs, Features, ranges: ranges) { WithinSyllable = true };
        StartSubstitution(shaper, script, horizontalRtl);
        bool legacy = shaper.SelectedScript == "guru";
        int dottedCircle = face.FindGlyph(0x25cc), viramaGlyph = face.FindGlyph(GurmukhiVirama);
        var consonantPositions = new Dictionary<int, GurmukhiPosition>();
        for (int start = 0; start < glyphs.Count;)
        {
            var first = glyphs[start];
            if (dottedCircle != 0 && brokenSyllables[first.Syllable])
                glyphs.Insert(start, new(dottedCircle, 0x25cc, first.Start, first.End) { Syllable = first.Syllable });
            int end = GurmukhiGlyphSyllableEnd(glyphs, start);
            if (end - start > 1) ReorderGurmukhiSyllable(glyphs, start, end, shaper, legacy, viramaGlyph, consonantPositions);
            start = end;
        }

        foreach (string feature in IndicFeatures)
        {
            var form = feature switch
            {
                "half" => GurmukhiForm.Half,
                "blwf" => GurmukhiForm.Below,
                "abvf" or "pstf" => GurmukhiForm.AfterBase,
                "pref" => GurmukhiForm.PreBase,
                _ => GurmukhiForm.None
            };
            // Gurmukhi has no reph. Ra can be formed below the base by the font.
            if (feature == "rphf") continue;
            if (form == GurmukhiForm.None) shaper.Apply(feature);
            else shaper.Apply(feature, glyph => (glyph.GurmukhiForm & form) != 0, constrainInput: true);
        }

        Dictionary<int, (int Start, int End)> reordered = null;
        for (int start = 0; start < glyphs.Count;)
        {
            int end = GurmukhiGlyphSyllableEnd(glyphs, start);
            FinishGurmukhiSyllable(glyphs, start, end);
            for (int i = start + 1; i < end; i++)
            {
                if (glyphs[i - 1].Start <= glyphs[i].Start && glyphs[i - 1].End <= glyphs[i].End) continue;
                var syllable = glyphs.GetRange(start, end - start);
                (reordered ??= [])[glyphs[start].Syllable] = (syllable.Min(g => g.Start), syllable.Max(g => g.End));
                break;
            }
            start = end;
        }

        shaper.ApplyPresentation(GurmukhiPresentation, GurmukhiCommon, constrainForms: true);
        return reordered;
    }

    private static int GurmukhiGlyphSyllableEnd(List<ShapedGlyph> glyphs, int start)
    {
        int end = start + 1;
        while (end < glyphs.Count && glyphs[end].Syllable == glyphs[start].Syllable) end++;
        return end;
    }

    private static void ReorderGurmukhiSyllable(List<ShapedGlyph> glyphs, int start, int end, OpenTypeShaper shaper,
        bool legacy, int viramaGlyph, Dictionary<int, GurmukhiPosition> consonantPositions)
    {
        bool Subjoined(string feature, int id) => shaper.WouldSubstitute(feature, viramaGlyph, id, zeroContext: !legacy) ||
            shaper.WouldSubstitute(feature, id, viramaGlyph, zeroContext: !legacy);
        int baseIndex = end;
        bool seenBelow = false;
        for (int i = end - 1; i >= start; i--)
        {
            var glyph = glyphs[i];
            var part = GurmukhiCategory(glyph.Scalar);
            if (part == GurmukhiPart.Joiner && i > start && glyphs[i - 1].Scalar == GurmukhiVirama) break;
            if (!GurmukhiBase(part)) continue;
            if (!consonantPositions.TryGetValue(glyph.Id, out var position))
            {
                position = Subjoined("blwf", glyph.Id) || Subjoined("vatu", glyph.Id) ? GurmukhiPosition.BelowBase :
                    Subjoined("pstf", glyph.Id) || Subjoined("pref", glyph.Id) ? GurmukhiPosition.AfterBase : GurmukhiPosition.Base;
                consonantPositions.Add(glyph.Id, position);
            }
            glyph.GurmukhiPosition = position;
            baseIndex = i;
            if (position == GurmukhiPosition.Base || position == GurmukhiPosition.AfterBase && seenBelow) break;
            seenBelow |= position == GurmukhiPosition.BelowBase;
        }

        if (legacy && baseIndex < end - 2)
        {
            int virama = glyphs.FindIndex(baseIndex + 1, end - baseIndex - 1, g => g.Scalar == GurmukhiVirama);
            if (virama >= 0)
            {
                int last = glyphs.FindLastIndex(end - 1, end - virama - 1, g => GurmukhiBase(GurmukhiCategory(g.Scalar)));
                if (last > virama) MoveGurmukhiGlyph(glyphs, virama, last);
            }
        }

        var lastPosition = GurmukhiPosition.BeforeBase;
        for (int i = start; i < end; i++)
        {
            var glyph = glyphs[i];
            var part = GurmukhiCategory(glyph.Scalar);
            glyph.GurmukhiPosition = part switch
            {
                GurmukhiPart.LeftVowel => GurmukhiPosition.LeftVowel,
                GurmukhiPart.Udaat => GurmukhiPosition.BelowBase,
                GurmukhiPart.Vowel or GurmukhiPart.PostVowel => GurmukhiPosition.Vowel,
                GurmukhiPart.Sign => GurmukhiPosition.Sign,
                _ when i == baseIndex => GurmukhiPosition.Base,
                _ when i < baseIndex && GurmukhiBase(part) => GurmukhiPosition.BeforeBase,
                GurmukhiPart.Consonant => glyph.GurmukhiPosition,
                GurmukhiPart.Virama when lastPosition == GurmukhiPosition.LeftVowel => GurmukhiPosition.Base,
                _ => lastPosition
            };
            if (part == GurmukhiPart.PostVowel && i > start && GurmukhiCategory(glyphs[i - 1].Scalar) == GurmukhiPart.Sign)
                glyphs[i - 1].GurmukhiPosition = GurmukhiPosition.Vowel;
            if (part != GurmukhiPart.Sign) lastPosition = glyph.GurmukhiPosition;
        }
        for (int i = baseIndex + 1, prefix = i; i < end; i++)
        {
            var part = GurmukhiCategory(glyphs[i].Scalar);
            if (GurmukhiBase(part))
                for (; prefix < i; prefix++) glyphs[prefix].GurmukhiPosition = glyphs[i].GurmukhiPosition;
            if (GurmukhiBase(part) || GurmukhiVowel(part)) prefix = i + 1;
        }

        var ordered = glyphs.GetRange(start, end - start).OrderBy(g => g.GurmukhiPosition).ToArray();
        for (int i = 0; i < ordered.Length; i++) glyphs[start + i] = ordered[i];
        baseIndex = glyphs.FindIndex(start, end - start, g => g.GurmukhiPosition == GurmukhiPosition.Base);
        if (baseIndex < 0) baseIndex = end;
        for (int i = start; i < baseIndex; i++)
            glyphs[i].GurmukhiForm = GurmukhiForm.Half | (legacy ? GurmukhiForm.None : GurmukhiForm.Below);
        for (int i = baseIndex + 1; i < end; i++) glyphs[i].GurmukhiForm = GurmukhiForm.Below | GurmukhiForm.AfterBase;
        for (int i = baseIndex + 1; i + 1 < end; i++)
        {
            if (!shaper.WouldSubstitute("pref", glyphs[i].Id, glyphs[i + 1].Id, zeroContext: !legacy)) continue;
            glyphs[i].GurmukhiForm |= GurmukhiForm.PreBase;
            glyphs[i + 1].GurmukhiForm |= GurmukhiForm.PreBase;
            break;
        }
        for (int i = start + 1; i < end; i++)
        {
            if (glyphs[i].Scalar != 0x200c) continue;
            for (int j = i - 1; j >= start; j--)
            {
                glyphs[j].GurmukhiForm &= ~GurmukhiForm.Half;
                if (GurmukhiBase(GurmukhiCategory(glyphs[j].Scalar))) break;
            }
        }
    }

    private static void FinishGurmukhiSyllable(List<ShapedGlyph> glyphs, int start, int end)
    {
        int baseIndex = glyphs.FindIndex(start, end - start, g => g.GurmukhiPosition == GurmukhiPosition.Base);
        if (baseIndex < 0) return;
        int preBaseForm = glyphs.FindIndex(baseIndex + 1, end - baseIndex - 1, g => (g.GurmukhiForm & GurmukhiForm.PreBase) != 0);
        if (preBaseForm >= 0 && glyphs[preBaseForm].ComponentCount == 1)
        {
            baseIndex = preBaseForm;
            while (baseIndex < end && glyphs[baseIndex].Scalar == GurmukhiVirama) baseIndex++;
            if (baseIndex == end) return;
            preBaseForm = -1;
        }

        int beforeBase = baseIndex;
        for (int i = baseIndex - 1; i >= start; i--)
        {
            var glyph = glyphs[i];
            if (glyph.Scalar == GurmukhiVirama && glyph.ComponentCount == 1 && (i + 1 == baseIndex || glyphs[i + 1].Scalar != 0x200d))
            {
                beforeBase = i + 1;
                break;
            }
            if (glyph.GurmukhiPosition == GurmukhiPosition.LeftVowel) beforeBase = i;
        }
        for (int i = beforeBase - 1; i >= start; i--)
        {
            if (glyphs[i].GurmukhiPosition == GurmukhiPosition.LeftVowel) MoveGurmukhiGlyph(glyphs, i, --beforeBase);
        }
        if (preBaseForm >= 0)
        {
            int target = baseIndex;
            while (target > start)
            {
                var preceding = glyphs[target - 1];
                if (GurmukhiVowel(GurmukhiCategory(preceding.Scalar))) break;
                if (preceding.Scalar == GurmukhiVirama && preceding.ComponentCount == 1)
                {
                    if (GurmukhiJoiner(GurmukhiCategory(glyphs[target].Scalar))) target++;
                    break;
                }
                target--;
            }
            MoveGurmukhiGlyph(glyphs, preBaseForm, target);
        }
        if (glyphs[start].GurmukhiPosition == GurmukhiPosition.LeftVowel &&
            (start == 0 || UnicodeTextData.Category(glyphs[start - 1].Scalar) is not (1 or 2) &&
                !UnicodeTextData.DefaultIgnorable(glyphs[start - 1].Scalar))) glyphs[start].ShapingForm = "init";
    }

    private static void MoveGurmukhiGlyph(List<ShapedGlyph> glyphs, int from, int to)
    {
        var glyph = glyphs[from];
        glyphs.RemoveAt(from);
        glyphs.Insert(to, glyph);
    }
}
