namespace WindEngine;

internal sealed partial class StbFontRun
{
    private const int GujaratiVirama = 0x0acd;
    private const int GujaratiRa = 0x0ab0;
    private static readonly string[] GujaratiBasic = ["nukt", "akhn", "rphf", "rkrf", "pref", "blwf", "abvf", "half", "pstf", "vatu", "cjct"];
    private static readonly string[] GujaratiUniversalSetup = ["locl", "ccmp", "nukt", "akhn"];
    private static readonly string[] GujaratiUniversalBasic = ["rkrf", "abvf", "blwf", "half", "pstf", "vatu", "cjct"];
    private static readonly string[] GujaratiCommon = ["rlig", "rclt", "calt", "clig"];

    private enum GujaratiPart { Other, Consonant, Vowel, Placeholder, Circle, Symbol, Nukta, Virama, Joiner, NonJoiner, Left, Above, Below, Right, Modifier, Accent }
    internal enum GujaratiPosition { Start, Reph, Left, PreBase, Base, BelowBase, AboveVowel, PostBase, PostVowel, Modifier, End }

    private static GujaratiPart GujaratiCategory(int scalar) => scalar switch
    {
        >= 0x0a95 and <= 0x0aa8 or >= 0x0aaa and <= 0x0ab0 or 0x0ab2 or 0x0ab3 or >= 0x0ab5 and <= 0x0ab9 or 0x0af9 => GujaratiPart.Consonant,
        >= 0x0a85 and <= 0x0a8d or >= 0x0a8f and <= 0x0a91 or 0x0a93 or 0x0a94 or 0x0ae0 or 0x0ae1 => GujaratiPart.Vowel,
        >= 0x0ae6 and <= 0x0aef or 0xa0 or 0x2011 or 0x2015 or 0x2022 or >= 0x25fb and <= 0x25fe => GujaratiPart.Placeholder,
        0x25cc => GujaratiPart.Circle,
        0x0abd => GujaratiPart.Symbol,
        0x0abc or 0x0afb or >= 0x0afd and <= 0x0aff => GujaratiPart.Nukta,
        GujaratiVirama => GujaratiPart.Virama,
        0x200d => GujaratiPart.Joiner,
        0x200c => GujaratiPart.NonJoiner,
        0x0abf => GujaratiPart.Left,
        0x0ac5 or 0x0ac7 or 0x0ac8 => GujaratiPart.Above,
        >= 0x0ac1 and <= 0x0ac4 or 0x0ae2 or 0x0ae3 => GujaratiPart.Below,
        0x0abe or 0x0ac0 or 0x0ac9 or 0x0acb or 0x0acc => GujaratiPart.Right,
        >= 0x0a81 and <= 0x0a83 => GujaratiPart.Modifier,
        0x0afa or 0x0afc or 0x0951 or 0x0952 or >= 0x1cd0 and <= 0x1ce8 or >= 0x1cf4 and <= 0x1cf9 => GujaratiPart.Accent,
        _ => GujaratiPart.Other
    };

    private static string GujaratiPlaceholderScript(int scalar, ReadOnlySpan<int> grapheme)
    {
        if (GujaratiCategory(scalar) is GujaratiPart.Circle or GujaratiPart.Placeholder)
            foreach (int part in grapheme[1..])
                if (UnicodeTextData.OpenTypeScript(part) == "gjr2") return "gjr2";
        return null;
    }

    private static bool GujaratiIsBase(GujaratiPart part) => part is GujaratiPart.Consonant or GujaratiPart.Vowel or GujaratiPart.Placeholder or GujaratiPart.Circle;
    private static bool GujaratiIsJoiner(GujaratiPart part) => part is GujaratiPart.Joiner or GujaratiPart.NonJoiner;
    private static bool GujaratiIsVowelSign(GujaratiPart part) => part is >= GujaratiPart.Left and <= GujaratiPart.Right;

    private static int GujaratiSyllableEnd(List<ShapedGlyph> glyphs, GujaratiPart[] parts, int[] afterJoiners, int start, bool universal, out bool broken)
    {
        GujaratiPart At(int index) => index < parts.Length ? parts[index] : GujaratiPart.Other;
        int cursor = start;
        void Eat(GujaratiPart part) { if (At(cursor) == part) cursor++; }
        void EatNuktas()
        {
            Eat(GujaratiPart.Nukta);
            Eat(GujaratiPart.Nukta);
        }

        var first = At(cursor);
        if (!universal && glyphs[start].Scalar == GujaratiRa && At(start + 1) == GujaratiPart.Virama && At(start + 2) is GujaratiPart.Vowel or GujaratiPart.Circle)
        {
            cursor += 2;
            first = At(cursor);
        }
        bool hasBase = GujaratiIsBase(first) || first == GujaratiPart.Symbol;
        if (hasBase)
        {
            cursor++;
            if (!universal && first == GujaratiPart.Consonant) Eat(GujaratiPart.Joiner);
        }
        EatNuktas();
        if (first != GujaratiPart.Symbol)
        {
            // ZWNJ after a virama ends the consonant syllable. ZWJ can request
            // an explicit half form with or without a following consonant.
            bool terminalVirama = false;
            while (true)
            {
                int halant = GujaratiIsJoiner(At(cursor)) && At(cursor + 1) == GujaratiPart.Virama ? cursor + 1 : cursor;
                if (At(halant) != GujaratiPart.Virama) break;
                cursor = halant + 1;
                terminalVirama = true;
                if (At(cursor) == GujaratiPart.NonJoiner)
                {
                    cursor++;
                    break;
                }
                if (At(cursor) == GujaratiPart.Joiner)
                {
                    cursor++;
                    Eat(GujaratiPart.Nukta);
                }
                if (At(cursor) != GujaratiPart.Consonant && !(universal && At(cursor) == GujaratiPart.Vowel)) break;
                cursor++;
                terminalVirama = false;
                if (!universal) Eat(GujaratiPart.Joiner);
                EatNuktas();
            }
            var lastVowel = GujaratiPart.Left;
            while (!terminalVirama)
            {
                int vowel = afterJoiners[cursor];
                var part = At(vowel);
                if (!GujaratiIsVowelSign(part) || universal && part < lastVowel) break;
                lastVowel = part;
                cursor = vowel + 1;
                if (!universal)
                {
                    Eat(GujaratiPart.Nukta);
                    Eat(GujaratiPart.Virama);
                }
            }
        }
        if (!universal && GujaratiIsJoiner(At(cursor)) && At(cursor + 1) == GujaratiPart.Modifier) cursor++;
        int modifiers = cursor;
        while (At(cursor) == GujaratiPart.Modifier && (universal || cursor - modifiers < 2)) cursor++;
        if (cursor > modifiers) Eat(GujaratiPart.NonJoiner);
        while (At(cursor) == GujaratiPart.Accent) cursor++;
        if (first == GujaratiPart.Vowel && cursor == start + 1) Eat(GujaratiPart.Joiner);
        broken = !hasBase && cursor > start;
        return Math.Max(start + 1, cursor);
    }

    private Dictionary<int, (int Start, int End)> ShapeGujarati(List<ShapedGlyph> glyphs, StbFontFace face, string script, string language,
        bool? horizontalRtl, TextFeatureSlice ranges)
    {
        bool universal = script == "gjr3";
        var shaper = new OpenTypeShaper(face.Tables, script, language, false, glyphs, Features, ranges: ranges)
        {
            // Joiners can be explicit lookup inputs but do not block a context that omits them.
            ContextualJoinerGlyph = face.FindGlyph(0x200d)
        };
        if (shaper.SelectedScript == "DFLT")
        {
            ApplySubstitution(glyphs, face.Tables, script, language, horizontalRtl, ranges);
            return null;
        }

        // USE leaves CGJ and ZWJ out of the syllable scan. Keep both in the
        // shaping buffer so lookups can still consume a joiner explicitly.
        var scan = universal ? glyphs.Where(g => g.Scalar is not (0x034f or 0x200d)).ToList() : glyphs;
        var parts = scan.Select(g => GujaratiCategory(g.Scalar)).ToArray();
        int[] afterJoiners = new int[parts.Length + 1];
        afterJoiners[^1] = parts.Length;
        for (int i = parts.Length - 1; i >= 0; i--)
            afterJoiners[i] = GujaratiIsJoiner(parts[i]) ? afterJoiners[i + 1] : i;
        int dottedCircle = face.FindGlyph(0x25cc);
        var brokenSyllables = new HashSet<int>();
        var sources = new List<(int Start, int End)>();
        for (int start = 0; start < parts.Length;)
        {
            int end = GujaratiSyllableEnd(scan, parts, afterJoiners, start, universal, out bool broken);
            for (int i = start; i < end; i++) scan[i].Syllable = sources.Count;
            if (broken && dottedCircle != 0) brokenSyllables.Add(sources.Count);
            sources.Add((scan[start].Start, scan[end - 1].End));
            start = end;
        }
        if (universal && scan.Count != glyphs.Count)
        {
            int syllable = 0;
            foreach (var glyph in glyphs)
            {
                if (glyph.Scalar is 0x034f or 0x200d) glyph.Syllable = syllable;
                else syllable = glyph.Syllable;
            }
            if (sources.Count == 0) sources.Add((glyphs[0].Start, glyphs[^1].End));
        }
        shaper.WithinSyllable = universal;
        StartSubstitution(shaper, script, horizontalRtl, deferLocalization: universal);
        shaper.WithinSyllable = true;
        if (universal)
            shaper.ApplyMaskedStage(GujaratiUniversalSetup);
        else
            InsertGujaratiCircles(glyphs, brokenSyllables, dottedCircle);

        bool legacy = shaper.SelectedScript == "gujr";
        int virama = face.FindGlyph(GujaratiVirama);
        var consonantPositions = new Dictionary<int, GujaratiPosition>();
        if (!universal)
            for (int start = 0; start < glyphs.Count;)
            {
                int end = GujaratiGlyphSyllableEnd(glyphs, start);
                PrepareGujaratiSyllable(glyphs, shaper, start, end, virama, legacy, consonantPositions);
                start = end;
            }

        if (universal)
        {
            ApplyGujaratiUniversalReorderingFeatures(glyphs, shaper);
            shaper.ApplyMaskedStage(GujaratiUniversalBasic);
            InsertGujaratiCircles(glyphs, brokenSyllables, dottedCircle);
        }
        else
            foreach (string feature in GujaratiBasic)
            {
                var mask = feature switch
                {
                    "rphf" => GujaratiForm.Reph, "pref" => GujaratiForm.PreBase, "blwf" => GujaratiForm.Below,
                    "abvf" or "pstf" => GujaratiForm.PostBase, "half" => GujaratiForm.Half, _ => GujaratiForm.None
                };
                if (mask == GujaratiForm.None) shaper.Apply(feature);
                else shaper.Apply(feature, g => (g.GujaratiForm & mask) != 0, constrainInput: true);
            }

        Dictionary<int, (int Start, int End)> reordered = null;
        for (int start = 0; start < glyphs.Count;)
        {
            int end = GujaratiGlyphSyllableEnd(glyphs, start);
            if (universal) ReorderGujaratiUniversalSyllable(glyphs, start, end);
            else FinishGujaratiSyllable(glyphs, start, end, virama);
            int previousSource = glyphs[start].Start;
            for (int i = start + 1; i < end; i++)
            {
                if (glyphs[i].Start < previousSource)
                {
                    (reordered ??= [])[glyphs[start].Syllable] = sources[glyphs[start].Syllable];
                    break;
                }
                previousSource = glyphs[i].Start;
            }
            start = end;
        }
        if (!universal) shaper.ApplyMaskedStage(IndicForms);
        shaper.WithinSyllable = false;
        if (universal) shaper.ApplyPresentation(IndicForms, GujaratiCommon);
        else shaper.ApplyPresentation([], GujaratiCommon);
        return reordered;
    }

    private static int GujaratiGlyphSyllableEnd(List<ShapedGlyph> glyphs, int start)
    {
        int end = start + 1;
        while (end < glyphs.Count && glyphs[end].Syllable == glyphs[start].Syllable) end++;
        return end;
    }

    private static void InsertGujaratiCircles(List<ShapedGlyph> glyphs, HashSet<int> brokenSyllables, int dottedCircle)
    {
        if (brokenSyllables.Count == 0) return;
        var repaired = new List<ShapedGlyph>(glyphs.Count + brokenSyllables.Count);
        int previous = -1;
        foreach (var glyph in glyphs)
        {
            if (glyph.Syllable != previous && brokenSyllables.Contains(glyph.Syllable))
                repaired.Add(new(dottedCircle, 0x25cc, glyph.Start, glyph.End) { Syllable = glyph.Syllable });
            repaired.Add(glyph);
            previous = glyph.Syllable;
        }
        glyphs.Clear();
        glyphs.AddRange(repaired);
    }

    private static void PrepareGujaratiSyllable(List<ShapedGlyph> glyphs, OpenTypeShaper shaper, int start, int end,
        int virama, bool legacy, Dictionary<int, GujaratiPosition> consonantPositions)
    {
        bool Forms(string tag, int first, int second) => shaper.WouldSubstitute(tag, first, second, zeroContext: !legacy);
        bool WithVirama(string tag, int id) => Forms(tag, virama, id) || Forms(tag, id, virama);
        for (int i = start; i < end; i++)
        {
            var glyph = glyphs[i];
            var part = GujaratiCategory(glyph.Scalar);
            if (!GujaratiIsBase(part)) continue;
            var position = GujaratiPosition.Base;
            if (part == GujaratiPart.Consonant && !consonantPositions.TryGetValue(glyph.Id, out position))
            {
                position = WithVirama("blwf", glyph.Id) || WithVirama("vatu", glyph.Id) ? GujaratiPosition.BelowBase :
                    WithVirama("pstf", glyph.Id) || WithVirama("pref", glyph.Id) ? GujaratiPosition.PostBase : GujaratiPosition.Base;
                consonantPositions.Add(glyph.Id, position);
            }
            glyph.GujaratiPosition = position;
        }
        int baseIndex = end;
        bool possibleReph = end - start > 2 && glyphs[start].Scalar == GujaratiRa && glyphs[start + 1].Scalar == GujaratiVirama &&
            !GujaratiIsJoiner(GujaratiCategory(glyphs[start + 2].Scalar)) && Forms("rphf", glyphs[start].Id, glyphs[start + 1].Id);
        int limit = start + (possibleReph ? 2 : 0);
        bool seenBelow = false;
        for (int i = end - 1; i >= limit; i--)
        {
            var glyph = glyphs[i];
            var part = GujaratiCategory(glyph.Scalar);
            if (part == GujaratiPart.Joiner && i > start && glyphs[i - 1].Scalar == GujaratiVirama) break;
            if (!GujaratiIsBase(part)) continue;
            var position = glyph.GujaratiPosition;
            baseIndex = i;
            if (position == GujaratiPosition.Base || position == GujaratiPosition.PostBase && seenBelow) break;
            seenBelow |= position == GujaratiPosition.BelowBase;
        }
        bool reph = possibleReph && baseIndex < end;
        if (possibleReph && !reph) baseIndex = start;
        var baseGlyph = baseIndex < end ? glyphs[baseIndex] : null;
        if (legacy && baseGlyph != null)
        {
            int halant = glyphs.FindIndex(baseIndex + 1, end - baseIndex - 1, g => g.Scalar == GujaratiVirama);
            int last = end - 1;
            while (last > halant && !GujaratiIsBase(GujaratiCategory(glyphs[last].Scalar))) last--;
            if (halant >= 0 && last > halant) MoveGujaratiGlyph(glyphs, halant, last);
        }

        var previous = GujaratiPosition.Start;
        var beforeLeftVowel = previous;
        int lastBaseOrVowel = baseIndex;
        for (int i = start; i < end; i++)
        {
            var glyph = glyphs[i];
            var part = GujaratiCategory(glyph.Scalar);
            if (GujaratiIsBase(part) && i > baseIndex)
            {
                for (int j = lastBaseOrVowel + 1; j < i; j++)
                    if (glyphs[j].GujaratiPosition < GujaratiPosition.Modifier) glyphs[j].GujaratiPosition = glyph.GujaratiPosition;
                lastBaseOrVowel = i;
            }
            glyph.GujaratiPosition = part switch
            {
                _ when reph && i < start + 2 => GujaratiPosition.Reph,
                GujaratiPart.Left => GujaratiPosition.Left,
                GujaratiPart.Above => GujaratiPosition.AboveVowel,
                GujaratiPart.Below or GujaratiPart.Right => GujaratiPosition.PostVowel,
                GujaratiPart.Nukta or GujaratiPart.Joiner or GujaratiPart.NonJoiner => previous,
                GujaratiPart.Virama => previous == GujaratiPosition.Left ? beforeLeftVowel : previous,
                GujaratiPart.Symbol or GujaratiPart.Modifier or GujaratiPart.Accent => GujaratiPosition.Modifier,
                _ when i < baseIndex => GujaratiIsBase(part) ? GujaratiPosition.PreBase : GujaratiPosition.End,
                _ when i == baseIndex => GujaratiPosition.Base,
                _ => glyph.GujaratiPosition
            };
            if (GujaratiIsVowelSign(part)) lastBaseOrVowel = i;
            if (glyph.GujaratiPosition == GujaratiPosition.Left && previous != GujaratiPosition.Left) beforeLeftVowel = previous;
            if (glyph.GujaratiPosition != GujaratiPosition.Modifier) previous = glyph.GujaratiPosition;
            glyph.GujaratiOriginalId = glyph.Id;
        }
        if (end - start > 1)
        {
            var ordered = glyphs.GetRange(start, end - start).OrderBy(g => g.GujaratiPosition).ToArray();
            for (int i = start; i < end; i++) glyphs[i] = ordered[i - start];
            var leftVowels = new List<(int Start, int End)>();
            for (int i = start; i < end; i++)
            {
                if (glyphs[i].GujaratiPosition != GujaratiPosition.Left || glyphs[i].Scalar != 0x0abf) continue;
                int groupEnd = i + 1;
                while (groupEnd < end && glyphs[groupEnd].GujaratiPosition == GujaratiPosition.Left && glyphs[groupEnd].Scalar != 0x0abf) groupEnd++;
                leftVowels.Add((i, groupEnd));
            }
            if (leftVowels.Count > 1)
            {
                int dest = leftVowels[0].Start;
                for (int i = leftVowels.Count - 1; i >= 0; i--)
                    for (int j = leftVowels[i].Start; j < leftVowels[i].End; j++) glyphs[dest++] = ordered[j - start];
            }
        }
        baseIndex = baseGlyph == null ? end : glyphs.IndexOf(baseGlyph, start, end - start);
        for (int i = start; i < end; i++)
        {
            var glyph = glyphs[i];
            if (glyph.GujaratiPosition == GujaratiPosition.Reph) glyph.GujaratiForm |= GujaratiForm.Reph;
            if (i < baseIndex) glyph.GujaratiForm |= GujaratiForm.Half | (legacy ? GujaratiForm.None : GujaratiForm.Below);
            if (i > baseIndex) glyph.GujaratiForm |= GujaratiForm.Below | GujaratiForm.PostBase;
            if (glyph.Scalar == 0x200c)
            {
                for (int j = i - 1; j >= start; j--)
                {
                    glyphs[j].GujaratiForm &= ~GujaratiForm.Half;
                    if (GujaratiIsBase(GujaratiCategory(glyphs[j].Scalar))) break;
                }
            }
        }
        for (int i = baseIndex + 1; i + 1 < end; i++)
        {
            if (!Forms("pref", glyphs[i].Id, glyphs[i + 1].Id)) continue;
            glyphs[i].GujaratiForm |= GujaratiForm.PreBase;
            glyphs[i + 1].GujaratiForm |= GujaratiForm.PreBase;
            break;
        }
    }

    private static void FinishGujaratiSyllable(List<ShapedGlyph> glyphs, int start, int end, int virama)
    {
        int baseIndex = start;
        while (baseIndex < end && glyphs[baseIndex].GujaratiPosition < GujaratiPosition.Base) baseIndex++;
        bool ExplicitVirama(int index) => index < end && glyphs[index].Scalar == GujaratiVirama && glyphs[index].Id == virama;
        int lastVirama = baseIndex - 1;
        while (lastVirama >= start && (!ExplicitVirama(lastVirama) || lastVirama + 1 < end && glyphs[lastVirama + 1].Scalar == 0x200d)) lastVirama--;
        for (int i = lastVirama - 1; i >= start; i--)
            if (glyphs[i].GujaratiPosition == GujaratiPosition.Left) MoveGujaratiGlyph(glyphs, i, lastVirama--);

        int reph = start;
        while (reph < end && glyphs[reph].GujaratiPosition != GujaratiPosition.Reph) reph++;
        if (reph < end && glyphs[reph].Id != glyphs[reph].GujaratiOriginalId && glyphs[reph].ComponentCount > 1)
        {
            int destination = reph + 1;
            while (destination < end && !ExplicitVirama(destination)) destination++;
            if (destination < end && destination + 1 < end && GujaratiIsJoiner(GujaratiCategory(glyphs[destination + 1].Scalar))) destination++;
            if (destination == end)
            {
                destination--;
                while (destination > start && glyphs[destination].GujaratiPosition == GujaratiPosition.Modifier) destination--;
            }
            MoveGujaratiGlyph(glyphs, reph, destination);
            if (reph < baseIndex && destination >= baseIndex) baseIndex--;
        }
        for (int i = baseIndex + 1; i < end; i++)
        {
            var glyph = glyphs[i];
            if ((glyph.GujaratiForm & GujaratiForm.PreBase) == 0 || glyph.ComponentCount == 1) continue;
            int destination = baseIndex;
            while (destination > start && !ExplicitVirama(destination - 1) && !GujaratiIsVowelSign(GujaratiCategory(glyphs[destination - 1].Scalar))) destination--;
            MoveGujaratiGlyph(glyphs, i, destination);
            break;
        }
    }

    private static void ApplyGujaratiUniversalReorderingFeatures(List<ShapedGlyph> glyphs, OpenTypeShaper shaper)
    {
        for (int i = 0, start = 0; i < glyphs.Count; i++)
        {
            var glyph = glyphs[i];
            if (glyph.Syllable != glyphs[start].Syllable) start = i;
            if (i - start < 3) glyph.GujaratiForm |= GujaratiForm.Reph;
            glyph.GujaratiOriginalId = glyph.Id;
        }
        shaper.Apply("rphf", g => (g.GujaratiForm & GujaratiForm.Reph) != 0, constrainInput: true);
        MarkFirstSubstitution(GujaratiPosition.Reph);
        shaper.Apply("pref");
        MarkFirstSubstitution(GujaratiPosition.Left);

        void MarkFirstSubstitution(GujaratiPosition position)
        {
            for (int i = 0, marked = -1; i < glyphs.Count; i++)
            {
                var glyph = glyphs[i];
                if (glyph.Id != glyph.GujaratiOriginalId && glyph.Syllable != marked)
                {
                    glyph.GujaratiPosition = position;
                    marked = glyph.Syllable;
                }
                glyph.GujaratiOriginalId = glyph.Id;
            }
        }
    }

    private static void ReorderGujaratiUniversalSyllable(List<ShapedGlyph> glyphs, int start, int end)
    {
        bool IsVirama(ShapedGlyph glyph) => glyph.Scalar == GujaratiVirama && glyph.ComponentCount == 1;
        if (glyphs[start].GujaratiPosition == GujaratiPosition.Reph)
        {
            int target = start + 1;
            while (target < end && !IsVirama(glyphs[target]) &&
                !GujaratiIsVowelSign(GujaratiCategory(glyphs[target].Scalar)) && GujaratiCategory(glyphs[target].Scalar) != GujaratiPart.Modifier) target++;
            MoveGujaratiGlyph(glyphs, start, target - 1);
        }
        for (int i = start, target = start; i < end; i++)
        {
            var glyph = glyphs[i];
            if (IsVirama(glyph)) target = i + 1;
            else if (glyph.Scalar == 0x0abf || glyph.GujaratiPosition == GujaratiPosition.Left) MoveGujaratiGlyph(glyphs, i, target);
        }
    }

    private static void MoveGujaratiGlyph(List<ShapedGlyph> glyphs, int from, int to)
    {
        if (from == to) return;
        var glyph = glyphs[from];
        glyphs.RemoveAt(from);
        glyphs.Insert(to, glyph);
    }
}

[Flags]
internal enum GujaratiForm : byte { None = 0, Reph = 1, PreBase = 2, Below = 4, PostBase = 8, Half = 16 }
