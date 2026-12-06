namespace WindEngine;

internal enum IndicPosition : byte
{
    Reph, LeftVowel, BeforeBase, Base, AboveVowel, AboveSign, BelowBase, BelowVowel, AfterBase, Vowel, Sign
}

[Flags]
internal enum IndicForm : byte { None = 0, Half = 1, Below = 2, AfterBase = 4, PreBase = 8, Reph = 16 }

internal sealed partial class StbFontRun
{
    private static readonly string[] IndicPresentation = ["init", "pres", "abvs", "blws", "psts", "haln"];
    private static readonly string[] IndicCommon = ["rlig", "rclt", "calt", "clig"];
    private enum IndicPart
    {
        Other, Consonant, Ra, VowelLetter, Placeholder, DottedCircle, Symbol, Virama, Nukta, Medial, Joiner, NonJoiner,
        LeftVowel, AboveVowel, BelowVowel, Vowel, PostVowel, Udaat, AboveSign, Sign
    }

    private sealed record IndicSyllableScript(int Virama, string LegacyTag, Func<int, IndicPart> Category, int RephRa = 0);
    private static readonly IndicSyllableScript GurmukhiIndic = new(0x0a4d, "guru", GurmukhiCategory);
    private static readonly IndicSyllableScript OdiaIndic = new(0x0b4d, "orya", OdiaCategory, RephRa: 0x0b30);

    private static bool IndicJoiner(IndicPart part) => part is IndicPart.Joiner or IndicPart.NonJoiner;
    private static bool IndicVowel(IndicPart part) => part is IndicPart.LeftVowel or IndicPart.AboveVowel or IndicPart.BelowVowel or
        IndicPart.Vowel or IndicPart.PostVowel or IndicPart.Udaat;
    private static bool IndicSign(IndicPart part) => part is IndicPart.Sign or IndicPart.AboveSign;
    private static bool IndicConsonant(IndicPart part) => part is IndicPart.Consonant or IndicPart.Ra;
    private static bool IndicBase(IndicPart part) => IndicConsonant(part) ||
        part is IndicPart.VowelLetter or IndicPart.Placeholder or IndicPart.DottedCircle or IndicPart.Medial;

    private static IndicPart CommonIndicCategory(int scalar) => scalar switch
    {
        0x25cc => IndicPart.DottedCircle,
        0x00a0 or 0x2015 or 0x2022 or >= 0x25fb and <= 0x25fe => IndicPart.Placeholder,
        0x200d => IndicPart.Joiner,
        0x200c => IndicPart.NonJoiner,
        _ => IndicPart.Other
    };

    private static int IndicSyllableEnd(IndicPart[] parts, int[] afterJoiners, int start, out bool broken)
    {
        int cursor = start;
        void Eat(IndicPart part) { if (parts[cursor] == part) cursor++; }
        void EatNuktas() { Eat(IndicPart.Nukta); Eat(IndicPart.Nukta); }
        void EatSigns()
        {
            if (IndicJoiner(parts[cursor]) && IndicSign(parts[cursor + 1])) cursor++;
            if (!IndicSign(parts[cursor])) return;
            cursor++;
            if (IndicSign(parts[cursor])) cursor++;
            Eat(IndicPart.NonJoiner);
        }

        if (parts[cursor] == IndicPart.Ra && parts[cursor + 1] == IndicPart.Virama &&
            parts[cursor + 2] is IndicPart.VowelLetter or IndicPart.DottedCircle) cursor += 2;
        var first = parts[cursor];
        if (first == IndicPart.Symbol)
        {
            broken = false;
            cursor++;
            Eat(IndicPart.Nukta);
            EatSigns();
            return cursor;
        }
        broken = !IndicBase(first) || first == IndicPart.Medial;
        if (!broken)
        {
            cursor++;
            if (IndicConsonant(first)) Eat(IndicPart.Joiner);
        }
        EatNuktas();
        int afterBase = cursor;

        bool finalVirama = false;
        while (true)
        {
            int virama = IndicJoiner(parts[cursor]) ? cursor + 1 : cursor;
            if (parts[virama] != IndicPart.Virama) break;
            cursor = virama + 1;
            finalVirama = true;
            if (parts[cursor] == IndicPart.NonJoiner) { cursor++; break; }
            if (parts[cursor] == IndicPart.Joiner) { cursor++; Eat(IndicPart.Nukta); }
            if (!IndicConsonant(parts[cursor])) break;
            finalVirama = false;
            cursor++;
            Eat(IndicPart.Joiner);
            EatNuktas();
        }

        if (!finalVirama)
        {
            Eat(IndicPart.Medial);
            while (true)
            {
                int vowel = afterJoiners[cursor];
                if (IndicSign(parts[vowel]) && parts[vowel + 1] == IndicPart.PostVowel) vowel++;
                if (!IndicVowel(parts[vowel])) break;
                cursor = vowel + 1;
                Eat(IndicPart.Nukta);
                Eat(IndicPart.Virama);
            }
        }
        EatSigns();
        if (cursor == afterBase && first == IndicPart.VowelLetter) Eat(IndicPart.Joiner);
        if (cursor != start) return cursor;
        broken = false;
        return start + 1;
    }

    private Dictionary<int, (int Start, int End)> ShapeIndicSyllables(List<ShapedGlyph> glyphs, StbFontFace face, string script, string language,
        bool? horizontalRtl, TextFeatureSlice ranges)
    {
        var plan = script is "ory2" or "ory3" ? OdiaIndic : GurmukhiIndic;
        if (plan == OdiaIndic) ExpandOdiaVowels(glyphs, face);
        var category = plan.Category;
        int virama = plan.Virama;
        var parts = new IndicPart[glyphs.Count + 1];
        var afterJoiners = new int[parts.Length];
        afterJoiners[^1] = glyphs.Count;
        for (int i = glyphs.Count - 1; i >= 0; i--)
        {
            parts[i] = category(glyphs[i].Scalar);
            afterJoiners[i] = IndicJoiner(parts[i]) ? afterJoiners[i + 1] : i;
        }

        var brokenSyllables = new List<bool>();
        for (int start = 0; start < glyphs.Count;)
        {
            int end = IndicSyllableEnd(parts, afterJoiners, start, out bool broken);
            for (int i = start; i < end; i++) glyphs[i].Syllable = brokenSyllables.Count;
            brokenSyllables.Add(broken);
            start = end;
        }

        var shaper = new OpenTypeShaper(face.Tables, script, language, false, glyphs, Features, ranges: ranges)
        {
            WithinSyllable = true,
            ContextualJoinerGlyph = face.FindGlyph(0x200d)
        };
        StartSubstitution(shaper, script, horizontalRtl);
        bool legacy = shaper.SelectedScript == plan.LegacyTag;
        int dottedCircle = face.FindGlyph(0x25cc), viramaGlyph = face.FindGlyph(virama);
        var consonantPositions = new Dictionary<int, IndicPosition>();
        for (int start = 0; start < glyphs.Count;)
        {
            var first = glyphs[start];
            if (dottedCircle != 0 && brokenSyllables[first.Syllable])
                glyphs.Insert(start, new(dottedCircle, 0x25cc, first.Start, first.End) { Syllable = first.Syllable });
            int end = IndicGlyphSyllableEnd(glyphs, start);
            if (end - start > 1) ReorderIndicSyllable(glyphs, start, end, shaper, legacy, viramaGlyph, consonantPositions, plan);
            start = end;
        }

        foreach (string feature in IndicFeatures)
        {
            var form = feature switch
            {
                "half" => IndicForm.Half,
                "blwf" => IndicForm.Below,
                "abvf" or "pstf" => IndicForm.AfterBase,
                "pref" => IndicForm.PreBase,
                "rphf" => IndicForm.Reph,
                _ => IndicForm.None
            };
            if (form == IndicForm.None) shaper.Apply(feature);
            else shaper.Apply(feature, glyph => (glyph.IndicForm & form) != 0, constrainInput: true);
        }

        Dictionary<int, (int Start, int End)> reordered = null;
        for (int start = 0; start < glyphs.Count;)
        {
            int end = IndicGlyphSyllableEnd(glyphs, start);
            FinishIndicSyllable(glyphs, start, end, plan);
            for (int i = start + 1; i < end; i++)
            {
                if (glyphs[i - 1].Start <= glyphs[i].Start && glyphs[i - 1].End <= glyphs[i].End) continue;
                var syllable = glyphs.GetRange(start, end - start);
                (reordered ??= [])[glyphs[start].Syllable] = (syllable.Min(g => g.Start), syllable.Max(g => g.End));
                break;
            }
            start = end;
        }

        shaper.ApplyPresentation(IndicPresentation, IndicCommon, constrainForms: true);
        return reordered;
    }

    private static int IndicGlyphSyllableEnd(List<ShapedGlyph> glyphs, int start)
    {
        int end = start + 1;
        while (end < glyphs.Count && glyphs[end].Syllable == glyphs[start].Syllable) end++;
        return end;
    }

    private static void ReorderIndicSyllable(List<ShapedGlyph> glyphs, int start, int end, OpenTypeShaper shaper,
        bool legacy, int viramaGlyph, Dictionary<int, IndicPosition> consonantPositions, IndicSyllableScript plan)
    {
        var category = plan.Category;
        int viramaScalar = plan.Virama;
        bool Subjoined(string feature, int id) => shaper.WouldSubstitute(feature, viramaGlyph, id, zeroContext: !legacy) ||
            shaper.WouldSubstitute(feature, id, viramaGlyph, zeroContext: !legacy);
        bool reph = start + 2 < end && glyphs[start].Scalar == plan.RephRa && glyphs[start + 1].Scalar == viramaScalar &&
            !IndicJoiner(category(glyphs[start + 2].Scalar)) &&
            shaper.WouldSubstitute("rphf", glyphs[start].Id, glyphs[start + 1].Id, zeroContext: !legacy);
        int baseIndex = end;
        bool seenBelow = false;
        for (int i = end - 1, first = reph ? start + 2 : start; i >= first; i--)
        {
            var glyph = glyphs[i];
            var part = category(glyph.Scalar);
            if (part == IndicPart.Joiner && i > start && glyphs[i - 1].Scalar == viramaScalar) break;
            if (!IndicBase(part)) continue;
            if (!consonantPositions.TryGetValue(glyph.Id, out var position))
            {
                position = Subjoined("blwf", glyph.Id) || Subjoined("vatu", glyph.Id) ? IndicPosition.BelowBase :
                    Subjoined("pstf", glyph.Id) || Subjoined("pref", glyph.Id) ? IndicPosition.AfterBase : IndicPosition.Base;
                consonantPositions.Add(glyph.Id, position);
            }
            glyph.IndicPosition = position;
            baseIndex = i;
            if (position == IndicPosition.Base || position == IndicPosition.AfterBase && seenBelow) break;
            seenBelow |= position == IndicPosition.BelowBase;
        }
        if (reph && baseIndex == end)
        {
            reph = false;
            baseIndex = start;
        }

        if (legacy && baseIndex < end - 2)
        {
            int virama = glyphs.FindIndex(baseIndex + 1, end - baseIndex - 1, g => g.Scalar == viramaScalar);
            if (virama >= 0)
            {
                int last = glyphs.FindLastIndex(end - 1, end - virama - 1, g => IndicBase(category(g.Scalar)));
                if (last > virama) MoveIndicGlyph(glyphs, virama, last);
            }
        }

        var lastPosition = IndicPosition.BeforeBase;
        for (int i = start; i < end; i++)
        {
            var glyph = glyphs[i];
            var part = category(glyph.Scalar);
            glyph.IndicPosition = part switch
            {
                _ when reph && i < start + 2 => IndicPosition.Reph,
                IndicPart.LeftVowel => IndicPosition.LeftVowel,
                IndicPart.AboveVowel => IndicPosition.AboveVowel,
                IndicPart.BelowVowel => IndicPosition.BelowVowel,
                IndicPart.Udaat => IndicPosition.BelowBase,
                IndicPart.Vowel or IndicPart.PostVowel => IndicPosition.Vowel,
                IndicPart.AboveSign => IndicPosition.AboveSign,
                IndicPart.Sign => IndicPosition.Sign,
                _ when i == baseIndex => IndicPosition.Base,
                _ when i < baseIndex && IndicBase(part) => IndicPosition.BeforeBase,
                IndicPart.Consonant or IndicPart.Ra => glyph.IndicPosition,
                IndicPart.Virama when lastPosition == IndicPosition.LeftVowel => IndicPosition.Base,
                _ => lastPosition
            };
            if (part == IndicPart.PostVowel && i > start && IndicSign(category(glyphs[i - 1].Scalar)))
                glyphs[i - 1].IndicPosition = IndicPosition.Vowel;
            if (part != IndicPart.Sign) lastPosition = glyph.IndicPosition;
        }
        for (int i = baseIndex + 1, prefix = i; i < end; i++)
        {
            var part = category(glyphs[i].Scalar);
            if (IndicBase(part))
                for (; prefix < i; prefix++) glyphs[prefix].IndicPosition = glyphs[i].IndicPosition;
            if (IndicBase(part) || IndicVowel(part)) prefix = i + 1;
        }

        var ordered = glyphs.GetRange(start, end - start).OrderBy(g => g.IndicPosition).ToArray();
        for (int i = 0; i < ordered.Length; i++) glyphs[start + i] = ordered[i];
        baseIndex = glyphs.FindIndex(start, end - start, g => g.IndicPosition == IndicPosition.Base);
        if (baseIndex < 0) baseIndex = end;
        for (int i = start; i < baseIndex; i++)
            glyphs[i].IndicForm = IndicForm.Half | (legacy ? IndicForm.None : IndicForm.Below);
        if (reph)
            for (int i = start; i < start + 2; i++) glyphs[i].IndicForm |= IndicForm.Reph;
        for (int i = baseIndex + 1; i < end; i++) glyphs[i].IndicForm = IndicForm.Below | IndicForm.AfterBase;
        for (int i = baseIndex + 1; i + 1 < end; i++)
        {
            if (!shaper.WouldSubstitute("pref", glyphs[i].Id, glyphs[i + 1].Id, zeroContext: !legacy)) continue;
            glyphs[i].IndicForm |= IndicForm.PreBase;
            glyphs[i + 1].IndicForm |= IndicForm.PreBase;
            break;
        }
        for (int i = start + 1; i < end; i++)
        {
            if (glyphs[i].Scalar != 0x200c) continue;
            for (int j = i - 1; j >= start; j--)
            {
                glyphs[j].IndicForm &= ~IndicForm.Half;
                if (IndicBase(category(glyphs[j].Scalar))) break;
            }
        }
    }

    private static void FinishIndicSyllable(List<ShapedGlyph> glyphs, int start, int end, IndicSyllableScript plan)
    {
        var category = plan.Category;
        int viramaScalar = plan.Virama;
        int baseIndex = glyphs.FindIndex(start, end - start, g => g.IndicPosition == IndicPosition.Base);
        if (baseIndex < 0) return;
        int preBaseForm = glyphs.FindIndex(baseIndex + 1, end - baseIndex - 1, g => (g.IndicForm & IndicForm.PreBase) != 0);
        if (preBaseForm >= 0 && glyphs[preBaseForm].ComponentCount == 1)
        {
            baseIndex = preBaseForm;
            while (baseIndex < end && glyphs[baseIndex].Scalar == viramaScalar) baseIndex++;
            if (baseIndex == end) return;
            preBaseForm = -1;
        }

        int beforeBase = baseIndex;
        for (int i = baseIndex - 1; i >= start; i--)
        {
            var glyph = glyphs[i];
            if (glyph.Scalar == viramaScalar && glyph.ComponentCount == 1 && (i + 1 == baseIndex || glyphs[i + 1].Scalar != 0x200d))
            {
                beforeBase = i + 1;
                break;
            }
            if (glyph.IndicPosition == IndicPosition.LeftVowel) beforeBase = i;
        }
        for (int i = beforeBase - 1; i >= start; i--)
        {
            if (glyphs[i].IndicPosition == IndicPosition.LeftVowel) MoveIndicGlyph(glyphs, i, --beforeBase);
        }
        if ((glyphs[start].IndicForm & IndicForm.Reph) != 0 && glyphs[start].ComponentCount > 1)
        {
            int target = baseIndex;
            for (int i = start + 1; i < baseIndex; i++)
            {
                if (glyphs[i].Scalar != viramaScalar || glyphs[i].ComponentCount != 1) continue;
                target = i;
                if (target + 1 < baseIndex && IndicJoiner(category(glyphs[target + 1].Scalar))) target++;
                break;
            }
            if (target == baseIndex)
                while (target + 1 < end && glyphs[target + 1].IndicPosition <= IndicPosition.AboveVowel) target++;
            MoveIndicGlyph(glyphs, start, target);
            if (target >= baseIndex) baseIndex--;
        }
        if (preBaseForm >= 0)
        {
            int target = baseIndex;
            while (target > start)
            {
                var preceding = glyphs[target - 1];
                if (IndicVowel(category(preceding.Scalar))) break;
                if (preceding.Scalar == viramaScalar && preceding.ComponentCount == 1)
                {
                    if (IndicJoiner(category(glyphs[target].Scalar))) target++;
                    break;
                }
                target--;
            }
            MoveIndicGlyph(glyphs, preBaseForm, target);
        }
        if (glyphs[start].IndicPosition == IndicPosition.LeftVowel &&
            (start == 0 || UnicodeTextData.Category(glyphs[start - 1].Scalar) is not (1 or 2) &&
                !UnicodeTextData.DefaultIgnorable(glyphs[start - 1].Scalar))) glyphs[start].ShapingForm = "init";
    }

    private static void MoveIndicGlyph(List<ShapedGlyph> glyphs, int from, int to)
    {
        var glyph = glyphs[from];
        glyphs.RemoveAt(from);
        glyphs.Insert(to, glyph);
    }
}
