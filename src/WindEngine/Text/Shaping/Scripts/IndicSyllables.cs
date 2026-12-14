using WindEngine.Fonts;
using WindEngine.Text.Shaping.OpenType;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Shaping.Scripts;

internal static class IndicSyllables
{
    internal static readonly string[] IndicSyllableBasic = ["nukt", "akhn", "rphf", "rkrf", "pref", "blwf", "abvf", "half", "pstf", "vatu", "cjct"];
    private static readonly string[] IndicSyllableCommon = ["rlig", "rclt", "calt", "clig"];

    internal enum IndicSyllablePart { Other, Consonant, Vowel, Placeholder, Circle, Symbol, Nukta, Virama, Joiner, NonJoiner, Left, Above, Below, Right, Modifier, Accent, Repha }
    internal readonly record struct IndicSyllableRules(int Virama, int Ra, Func<int, IndicSyllablePart> Category, int Repha = 0)
    {
        internal bool LogicalRepha => Repha != 0;
    }

    internal static readonly IndicSyllableRules GujaratiRules = new(0x0acd, 0x0ab0, GujaratiCategory);
    internal static readonly IndicSyllableRules MalayalamRules = new(0x0d4d, 0x0d30, MalayalamRuleset.MalayalamCategory, 0x0d4e);

    internal static IndicSyllablePart IndicSyllableCommonCategory(int scalar) => scalar switch
    {
        0x25cc => IndicSyllablePart.Circle,
        0xa0 or 0x2011 or 0x2015 or 0x2022 or >= 0x25fb and <= 0x25fe => IndicSyllablePart.Placeholder,
        0x0951 or 0x0952 or >= 0x1cd0 and <= 0x1ce8 or >= 0x1cf4 and <= 0x1cf9 => IndicSyllablePart.Accent,
        _ => IndicSyllablePart.Other
    };
    internal enum IndicSyllablePosition { Start, Reph, Left, PreBase, Base, BelowBase, AboveVowel, PostBase, PostVowel, Modifier, End }

    private static IndicSyllablePart GujaratiCategory(int scalar) => scalar switch
    {
        >= 0x0a95 and <= 0x0aa8 or >= 0x0aaa and <= 0x0ab0 or 0x0ab2 or 0x0ab3 or >= 0x0ab5 and <= 0x0ab9 or 0x0af9 => IndicSyllablePart.Consonant,
        >= 0x0a85 and <= 0x0a8d or >= 0x0a8f and <= 0x0a91 or 0x0a93 or 0x0a94 or 0x0ae0 or 0x0ae1 => IndicSyllablePart.Vowel,
        >= 0x0ae6 and <= 0x0aef => IndicSyllablePart.Placeholder,
        0x0abd => IndicSyllablePart.Symbol,
        0x0abc or 0x0afb or >= 0x0afd and <= 0x0aff => IndicSyllablePart.Nukta,
        0x0acd => IndicSyllablePart.Virama,
        0x200d => IndicSyllablePart.Joiner,
        0x200c => IndicSyllablePart.NonJoiner,
        0x0abf => IndicSyllablePart.Left,
        0x0ac5 or 0x0ac7 or 0x0ac8 => IndicSyllablePart.Above,
        >= 0x0ac1 and <= 0x0ac4 or 0x0ae2 or 0x0ae3 => IndicSyllablePart.Below,
        0x0abe or 0x0ac0 or 0x0ac9 or 0x0acb or 0x0acc => IndicSyllablePart.Right,
        >= 0x0a81 and <= 0x0a83 => IndicSyllablePart.Modifier,
        0x0afa or 0x0afc => IndicSyllablePart.Accent,
        _ => IndicSyllableCommonCategory(scalar)
    };

    internal static string IndicPlaceholderScript(int scalar, ReadOnlySpan<int> grapheme, string inherited)
    {
        // Grantha also uses the Tamil digits and historical numbers.
        bool tamilNumber = scalar is >= 0x0be6 and <= 0x0bf2;
        if (tamilNumber && inherited == "gran") return inherited;
        bool placeholder = IndicSyllableCommonCategory(scalar) is IndicSyllablePart.Circle or IndicSyllablePart.Placeholder;
        if (!tamilNumber && !placeholder && scalar is not (0x0020 or 0x002d or 0x2010)) return null;
        foreach (int part in BclCompat.ReadOnlyItems(grapheme[1..]))
        {
            string script = UnicodeTextData.OpenTypeScript(part);
            if (script == "gran" || !tamilNumber && (script is "sund" or "tibt" or "cakm" or "lana" ||
                placeholder && script is "gjr2" or "mlm2" or "bali" or "java")) return script;
        }
        return null;
    }

    // Preserve source offsets when OpenType shapes the two pieces of a vowel sign separately.
    internal static void ExpandSplitVowels(List<ShapedGlyph> glyphs, FontFace face, Func<int, (int First, int Second)> parts)
    {
        List<ShapedGlyph> expanded = null;
        for (int i = 0; i < glyphs.Count; i++)
        {
            var glyph = glyphs[i];
            var (first, second) = glyph.HasVariationSelector ? default : parts(glyph.Scalar);
            if (first != 0)
            {
                int firstId = face.FindGlyph(first), secondId = face.FindGlyph(second);
                if (firstId != 0 && secondId != 0)
                {
                    expanded ??= glyphs.GetRange(0, i);
                    expanded.Add(new(firstId, first, glyph.Start, glyph.End));
                    glyph.Scalar = second;
                    glyph.Id = secondId;
                }
            }
            expanded?.Add(glyph);
        }
        if (expanded == null) return;
        glyphs.Clear();
        glyphs.AddRange(expanded);
    }

    internal static bool IndicIsBase(IndicSyllablePart part) => part is IndicSyllablePart.Consonant or IndicSyllablePart.Vowel or IndicSyllablePart.Placeholder or IndicSyllablePart.Circle;
    internal static bool IndicIsJoiner(IndicSyllablePart part) => part is IndicSyllablePart.Joiner or IndicSyllablePart.NonJoiner;
    private static bool IndicIsVowelSign(IndicSyllablePart part) => part is >= IndicSyllablePart.Left and <= IndicSyllablePart.Right;

    private static int FindIndicSyllableEnd(List<ShapedGlyph> glyphs, IndicSyllablePart[] parts, int[] afterJoiners, int start, bool universal, IndicSyllableRules rules, out bool broken)
    {
        IndicSyllablePart At(int index) => index < parts.Length ? parts[index] : IndicSyllablePart.Other;
        int cursor = start;
        void Eat(IndicSyllablePart part) { if (At(cursor) == part) cursor++; }
        void EatNuktas()
        {
            Eat(IndicSyllablePart.Nukta);
            Eat(IndicSyllablePart.Nukta);
        }

        var first = At(cursor);
        if (first == IndicSyllablePart.Repha) first = At(++cursor);
        if (!universal && glyphs[start].Scalar == rules.Ra && At(start + 1) == IndicSyllablePart.Virama && At(start + 2) is IndicSyllablePart.Vowel or IndicSyllablePart.Circle)
        {
            cursor += 2;
            first = At(cursor);
        }
        bool hasBase = IndicIsBase(first) || first == IndicSyllablePart.Symbol;
        if (hasBase)
        {
            cursor++;
            if (!universal && first == IndicSyllablePart.Consonant) Eat(IndicSyllablePart.Joiner);
        }
        EatNuktas();
        if (first != IndicSyllablePart.Symbol)
        {
            // ZWNJ after a virama ends the consonant syllable. ZWJ can request
            // an explicit half form with or without a following consonant.
            bool terminalVirama = false;
            while (true)
            {
                int halant = IndicIsJoiner(At(cursor)) && At(cursor + 1) == IndicSyllablePart.Virama ? cursor + 1 : cursor;
                if (At(halant) != IndicSyllablePart.Virama) break;
                cursor = halant + 1;
                terminalVirama = true;
                if (At(cursor) == IndicSyllablePart.NonJoiner)
                {
                    cursor++;
                    break;
                }
                if (At(cursor) == IndicSyllablePart.Joiner)
                {
                    cursor++;
                    Eat(IndicSyllablePart.Nukta);
                }
                if (At(cursor) != IndicSyllablePart.Consonant && !(universal && At(cursor) == IndicSyllablePart.Vowel)) break;
                cursor++;
                terminalVirama = false;
                if (!universal) Eat(IndicSyllablePart.Joiner);
                EatNuktas();
            }
            var lastVowel = IndicSyllablePart.Left;
            while (!terminalVirama)
            {
                int vowel = afterJoiners[cursor];
                var part = At(vowel);
                if (!IndicIsVowelSign(part) || universal && part < lastVowel) break;
                lastVowel = part;
                cursor = vowel + 1;
                if (!universal)
                {
                    Eat(IndicSyllablePart.Nukta);
                    Eat(IndicSyllablePart.Virama);
                }
            }
        }
        if (!universal && IndicIsJoiner(At(cursor)) && At(cursor + 1) == IndicSyllablePart.Modifier) cursor++;
        int modifiers = cursor;
        while (At(cursor) == IndicSyllablePart.Modifier && (universal || cursor - modifiers < 2)) cursor++;
        if (cursor > modifiers) Eat(IndicSyllablePart.NonJoiner);
        while (At(cursor) == IndicSyllablePart.Accent) cursor++;
        if (first == IndicSyllablePart.Vowel && cursor == start + 1) Eat(IndicSyllablePart.Joiner);
        broken = !hasBase && cursor > start;
        return Math.Max(start + 1, cursor);
    }

    internal static Dictionary<int, (int Start, int End)> ShapeGujaratiOrMalayalam(ScriptOptions options, List<ShapedGlyph> glyphs, FontFace face, string script,
        bool? horizontalRtl, TextFeatureSlice ranges, IndicSyllableRules rules)
    {
        bool universal = script[3] == '3';
        var shaper = new OpenTypeShaper(face.Tables, script, options.Language, false, glyphs, options.Features, ranges: ranges)
        {
            // Joiners can be explicit lookup inputs but do not block a context that omits them.
            ContextualJoinerGlyph = face.FindGlyph(0x200d)
        };
        if (shaper.SelectedScript == "DFLT")
        {
            SubstitutionPlan.ApplySubstitution(options, glyphs, face.Tables, script, horizontalRtl, ranges);
            return null;
        }

        // USE leaves CGJ and ZWJ out of the syllable scan. Keep both in the
        // shaping buffer so lookups can still consume a joiner explicitly.
        var scan = universal ? glyphs.Where(g => g.Scalar is not (0x034f or 0x200d)).ToList() : glyphs;
        var parts = scan.Select(g => rules.Category(g.Scalar)).ToArray();
        int[] afterJoiners = new int[parts.Length + 1];
        afterJoiners[^1] = parts.Length;
        for (int i = parts.Length - 1; i >= 0; i--)
            afterJoiners[i] = IndicIsJoiner(parts[i]) ? afterJoiners[i + 1] : i;
        int dottedCircle = face.FindGlyph(0x25cc);
        var brokenSyllables = new HashSet<int>();
        var sources = new List<(int Start, int End)>();
        for (int start = 0; start < parts.Length;)
        {
            int end = FindIndicSyllableEnd(scan, parts, afterJoiners, start, universal, rules, out bool broken);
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
        SubstitutionPlan.StartSubstitution(shaper, script, horizontalRtl, deferLocalization: universal);
        shaper.WithinSyllable = true;
        if (universal)
            shaper.ApplyMaskedStage(UniversalShaper.UseInitial);
        else
            InsertIndicCircles(glyphs, brokenSyllables, dottedCircle, rules.Repha);

        bool legacy = shaper.SelectedScript is "gujr" or "mlym";
        int virama = face.FindGlyph(rules.Virama);
        var consonantPositions = new Dictionary<int, IndicSyllablePosition>();
        if (!universal)
            for (int start = 0; start < glyphs.Count;)
            {
                int end = FindSyllableGlyphEnd(glyphs, start);
                PrepareIndicSyllable(glyphs, shaper, start, end, virama, legacy, consonantPositions, rules);
                start = end;
            }

        if (universal)
        {
            ApplyIndicUniversalReorderingFeatures(glyphs, shaper, rules);
            shaper.ApplyMaskedStage(UniversalShaper.UseBasic);
            InsertIndicCircles(glyphs, brokenSyllables, dottedCircle, rules.Repha);
        }
        else
            foreach (string feature in IndicSyllableBasic)
            {
                var mask = feature switch
                {
                    "rphf" => IndicSyllableMask.Reph, "pref" => IndicSyllableMask.PreBase, "blwf" => IndicSyllableMask.Below,
                    "abvf" or "pstf" => IndicSyllableMask.PostBase, "half" => IndicSyllableMask.Half, _ => IndicSyllableMask.None
                };
                if (mask == IndicSyllableMask.None) shaper.Apply(feature);
                else shaper.Apply(feature, g => (g.IndicSyllableMask & mask) != 0, constrainInput: true);
            }

        Dictionary<int, (int Start, int End)> reordered = null;
        for (int start = 0; start < glyphs.Count;)
        {
            int end = FindSyllableGlyphEnd(glyphs, start);
            if (universal) ReorderIndicUniversalSyllable(glyphs, start, end, rules);
            else if (rules.LogicalRepha) MalayalamRuleset.FinishMalayalamSyllable(glyphs, start, end, virama);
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
        if (!universal) shaper.ApplyMaskedStage(SubstitutionPlan.IndicForms);
        shaper.WithinSyllable = false;
        if (universal) shaper.ApplyPresentation(SubstitutionPlan.IndicForms, IndicSyllableCommon);
        else shaper.ApplyPresentation([], IndicSyllableCommon);
        return reordered;
    }

    internal static int FindSyllableGlyphEnd(List<ShapedGlyph> glyphs, int start)
    {
        int end = start + 1;
        while (end < glyphs.Count && glyphs[end].Syllable == glyphs[start].Syllable) end++;
        return end;
    }

    private static void InsertIndicCircles(List<ShapedGlyph> glyphs, HashSet<int> brokenSyllables, int dottedCircle, int repha)
    {
        if (brokenSyllables.Count == 0) return;
        var repaired = new List<ShapedGlyph>(glyphs.Count + brokenSyllables.Count);
        for (int start = 0; start < glyphs.Count;)
        {
            int end = FindSyllableGlyphEnd(glyphs, start);
            int at = start;
            while (at < end && glyphs[at].Scalar == repha) repaired.Add(glyphs[at++]);
            if (brokenSyllables.Contains(glyphs[start].Syllable))
                repaired.Add(new(dottedCircle, 0x25cc, glyphs[start].Start, glyphs[start].End) { Syllable = glyphs[start].Syllable });
            for (; at < end; at++) repaired.Add(glyphs[at]);
            start = end;
        }
        glyphs.Clear();
        glyphs.AddRange(repaired);
    }

    private static void PrepareIndicSyllable(List<ShapedGlyph> glyphs, OpenTypeShaper shaper, int start, int end,
        int virama, bool legacy, Dictionary<int, IndicSyllablePosition> consonantPositions, IndicSyllableRules rules)
    {
        bool Forms(string tag, int first, int second) => shaper.WouldSubstitute(tag, first, second, zeroContext: !legacy && !rules.LogicalRepha);
        bool WithVirama(string tag, int id) => Forms(tag, virama, id) || Forms(tag, id, virama);
        for (int i = start; i < end; i++)
        {
            var glyph = glyphs[i];
            var part = rules.Category(glyph.Scalar);
            if (!IndicIsBase(part)) continue;
            var position = IndicSyllablePosition.Base;
            if (part == IndicSyllablePart.Consonant && !consonantPositions.TryGetValue(glyph.Id, out position))
            {
                position = WithVirama("blwf", glyph.Id) || WithVirama("vatu", glyph.Id) ? IndicSyllablePosition.BelowBase :
                    WithVirama("pstf", glyph.Id) || WithVirama("pref", glyph.Id) ? IndicSyllablePosition.PostBase : IndicSyllablePosition.Base;
                consonantPositions.Add(glyph.Id, position);
            }
            glyph.IndicSyllablePosition = position;
        }
        int baseIndex = end;
        bool logicalReph = rules.LogicalRepha && glyphs[start].Scalar == rules.Repha;
        bool possibleReph = !rules.LogicalRepha && end - start > 2 && glyphs[start].Scalar == rules.Ra && glyphs[start + 1].Scalar == rules.Virama &&
            !IndicIsJoiner(rules.Category(glyphs[start + 2].Scalar)) && Forms("rphf", glyphs[start].Id, glyphs[start + 1].Id);
        int limit = start + (logicalReph ? 1 : possibleReph ? 2 : 0);
        bool seenBelow = false;
        for (int i = end - 1; i >= limit; i--)
        {
            var glyph = glyphs[i];
            var part = rules.Category(glyph.Scalar);
            if (part == IndicSyllablePart.Joiner && i > start && glyphs[i - 1].Scalar == rules.Virama) break;
            if (!IndicIsBase(part)) continue;
            var position = glyph.IndicSyllablePosition;
            baseIndex = i;
            if (position == IndicSyllablePosition.Base || position == IndicSyllablePosition.PostBase && seenBelow) break;
            seenBelow |= position == IndicSyllablePosition.BelowBase;
        }
        bool reph = (logicalReph || possibleReph) && baseIndex < end;
        if ((logicalReph || possibleReph) && !reph) baseIndex = start;
        var baseGlyph = baseIndex < end ? glyphs[baseIndex] : null;
        if (legacy && baseGlyph != null)
        {
            int halant = glyphs.FindIndex(baseIndex + 1, end - baseIndex - 1, g => g.Scalar == rules.Virama);
            int last = end - 1;
            while (last > halant && !IndicIsBase(rules.Category(glyphs[last].Scalar))) last--;
            if (halant >= 0 && last > halant) MoveGlyphInSyllable(glyphs, halant, last);
        }

        var previous = IndicSyllablePosition.Start;
        var beforeLeftVowel = previous;
        int lastBaseOrVowel = baseIndex;
        for (int i = start; i < end; i++)
        {
            var glyph = glyphs[i];
            var part = rules.Category(glyph.Scalar);
            if (IndicIsBase(part) && i > baseIndex)
            {
                for (int j = lastBaseOrVowel + 1; j < i; j++)
                    if (glyphs[j].IndicSyllablePosition < IndicSyllablePosition.Modifier) glyphs[j].IndicSyllablePosition = glyph.IndicSyllablePosition;
                lastBaseOrVowel = i;
            }
            glyph.IndicSyllablePosition = part switch
            {
                _ when reph && i < limit => IndicSyllablePosition.Reph,
                IndicSyllablePart.Left => IndicSyllablePosition.Left,
                IndicSyllablePart.Above => IndicSyllablePosition.AboveVowel,
                IndicSyllablePart.Below or IndicSyllablePart.Right => IndicSyllablePosition.PostVowel,
                IndicSyllablePart.Nukta or IndicSyllablePart.Joiner or IndicSyllablePart.NonJoiner => previous,
                IndicSyllablePart.Virama => previous == IndicSyllablePosition.Left ? beforeLeftVowel : previous,
                IndicSyllablePart.Symbol or IndicSyllablePart.Modifier or IndicSyllablePart.Accent => IndicSyllablePosition.Modifier,
                _ when i < baseIndex => IndicIsBase(part) ? IndicSyllablePosition.PreBase : IndicSyllablePosition.End,
                _ when i == baseIndex => IndicSyllablePosition.Base,
                _ => glyph.IndicSyllablePosition
            };
            if (IndicIsVowelSign(part)) lastBaseOrVowel = i;
            if (glyph.IndicSyllablePosition == IndicSyllablePosition.Left && previous != IndicSyllablePosition.Left) beforeLeftVowel = previous;
            if (glyph.IndicSyllablePosition != IndicSyllablePosition.Modifier) previous = glyph.IndicSyllablePosition;
            glyph.IndicSyllableInputId = glyph.Id;
        }
        if (end - start > 1)
        {
            var ordered = glyphs.GetRange(start, end - start).OrderBy(g => g.IndicSyllablePosition).ToArray();
            for (int i = start; i < end; i++) glyphs[i] = ordered[i - start];
            var leftVowels = new List<(int Start, int End)>();
            for (int i = start; i < end; i++)
            {
                if (glyphs[i].IndicSyllablePosition != IndicSyllablePosition.Left || rules.Category(glyphs[i].Scalar) != IndicSyllablePart.Left) continue;
                int groupEnd = i + 1;
                while (groupEnd < end && glyphs[groupEnd].IndicSyllablePosition == IndicSyllablePosition.Left && rules.Category(glyphs[groupEnd].Scalar) != IndicSyllablePart.Left) groupEnd++;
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
            if (glyph.IndicSyllablePosition == IndicSyllablePosition.Reph) glyph.IndicSyllableMask |= IndicSyllableMask.Reph;
            if (i < baseIndex) glyph.IndicSyllableMask |= IndicSyllableMask.Half | (legacy ? IndicSyllableMask.None : IndicSyllableMask.Below);
            if (i > baseIndex) glyph.IndicSyllableMask |= IndicSyllableMask.Below | IndicSyllableMask.PostBase;
            if (glyph.Scalar == 0x200c)
            {
                for (int j = i - 1; j >= start; j--)
                {
                    glyphs[j].IndicSyllableMask &= ~IndicSyllableMask.Half;
                    if (IndicIsBase(rules.Category(glyphs[j].Scalar))) break;
                }
            }
        }
        for (int i = baseIndex + 1; i + 1 < end; i++)
        {
            if (!Forms("pref", glyphs[i].Id, glyphs[i + 1].Id)) continue;
            glyphs[i].IndicSyllableMask |= IndicSyllableMask.PreBase;
            glyphs[i + 1].IndicSyllableMask |= IndicSyllableMask.PreBase;
            break;
        }
    }

    private static void FinishGujaratiSyllable(List<ShapedGlyph> glyphs, int start, int end, int virama)
    {
        int baseIndex = start;
        while (baseIndex < end && glyphs[baseIndex].IndicSyllablePosition < IndicSyllablePosition.Base) baseIndex++;
        bool ExplicitVirama(int index) => index < end && glyphs[index].Scalar == GujaratiRules.Virama && glyphs[index].Id == virama;
        int lastVirama = baseIndex - 1;
        while (lastVirama >= start && (!ExplicitVirama(lastVirama) || lastVirama + 1 < end && glyphs[lastVirama + 1].Scalar == 0x200d)) lastVirama--;
        for (int i = lastVirama - 1; i >= start; i--)
            if (glyphs[i].IndicSyllablePosition == IndicSyllablePosition.Left) MoveGlyphInSyllable(glyphs, i, lastVirama--);

        int reph = start;
        while (reph < end && glyphs[reph].IndicSyllablePosition != IndicSyllablePosition.Reph) reph++;
        if (reph < end && glyphs[reph].Id != glyphs[reph].IndicSyllableInputId && glyphs[reph].ComponentCount > 1)
        {
            int destination = reph + 1;
            while (destination < end && !ExplicitVirama(destination)) destination++;
            if (destination < end && destination + 1 < end && IndicIsJoiner(GujaratiCategory(glyphs[destination + 1].Scalar))) destination++;
            if (destination == end)
            {
                destination--;
                while (destination > start && glyphs[destination].IndicSyllablePosition == IndicSyllablePosition.Modifier) destination--;
            }
            MoveGlyphInSyllable(glyphs, reph, destination);
            if (reph < baseIndex && destination >= baseIndex) baseIndex--;
        }
        for (int i = baseIndex + 1; i < end; i++)
        {
            var glyph = glyphs[i];
            if ((glyph.IndicSyllableMask & IndicSyllableMask.PreBase) == 0 || glyph.ComponentCount == 1) continue;
            int destination = baseIndex;
            while (destination > start && !ExplicitVirama(destination - 1) && !IndicIsVowelSign(GujaratiCategory(glyphs[destination - 1].Scalar))) destination--;
            MoveGlyphInSyllable(glyphs, i, destination);
            break;
        }
    }

    private static void ApplyIndicUniversalReorderingFeatures(List<ShapedGlyph> glyphs, OpenTypeShaper shaper, IndicSyllableRules rules)
    {
        for (int i = 0, start = 0; i < glyphs.Count; i++)
        {
            var glyph = glyphs[i];
            if (glyph.Syllable != glyphs[start].Syllable) start = i;
            if (i - start < (glyphs[start].Scalar == rules.Repha ? 1 : 3)) glyph.IndicSyllableMask |= IndicSyllableMask.Reph;
            if (glyph.Scalar == rules.Repha) glyph.IndicSyllablePosition = IndicSyllablePosition.Reph;
            glyph.IndicSyllableInputId = glyph.Id;
        }
        shaper.Apply("rphf", g => (g.IndicSyllableMask & IndicSyllableMask.Reph) != 0, constrainInput: true);
        MarkFirstSubstitution(IndicSyllablePosition.Reph);
        shaper.Apply("pref");
        MarkFirstSubstitution(IndicSyllablePosition.Left);

        void MarkFirstSubstitution(IndicSyllablePosition position)
        {
            for (int i = 0, marked = -1; i < glyphs.Count; i++)
            {
                var glyph = glyphs[i];
                if (glyph.Id != glyph.IndicSyllableInputId && glyph.Syllable != marked)
                {
                    glyph.IndicSyllablePosition = position;
                    marked = glyph.Syllable;
                }
                glyph.IndicSyllableInputId = glyph.Id;
            }
        }
    }

    private static void ReorderIndicUniversalSyllable(List<ShapedGlyph> glyphs, int start, int end, IndicSyllableRules rules)
    {
        bool IsVirama(ShapedGlyph glyph) => glyph.Scalar == rules.Virama && glyph.ComponentCount == 1;
        if (glyphs[start].IndicSyllablePosition == IndicSyllablePosition.Reph)
        {
            int target = start + 1;
            while (target < end && !IsVirama(glyphs[target]) &&
                !IndicIsVowelSign(rules.Category(glyphs[target].Scalar)) && rules.Category(glyphs[target].Scalar) != IndicSyllablePart.Modifier) target++;
            MoveGlyphInSyllable(glyphs, start, target - 1);
        }
        for (int i = start, target = start; i < end; i++)
        {
            var glyph = glyphs[i];
            if (IsVirama(glyph)) target = i + 1;
            else if (rules.Category(glyph.Scalar) == IndicSyllablePart.Left || glyph.IndicSyllablePosition == IndicSyllablePosition.Left) MoveGlyphInSyllable(glyphs, i, target);
        }
    }

    internal static void MoveGlyphInSyllable(List<ShapedGlyph> glyphs, int from, int to)
    {
        if (from == to) return;
        var glyph = glyphs[from];
        glyphs.RemoveAt(from);
        glyphs.Insert(to, glyph);
    }
}

[Flags]
internal enum IndicSyllableMask : byte { None = 0, Reph = 1, PreBase = 2, Below = 4, PostBase = 8, Half = 16
}
