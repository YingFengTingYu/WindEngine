using System.Runtime.InteropServices;
using WindEngine.Fonts;
using WindEngine.Text.Shaping.OpenType;

namespace WindEngine.Text.Shaping.Scripts;

internal static class TeluguShaper
{
    private const int TeluguVirama = 0x0c4d, TeluguRa = 0x0c30;
    private static readonly string[] TeluguLocalization = ["locl", "ccmp"];
    private static readonly string[] TeluguCommon = ["rlig", "rclt", "calt", "clig"];
    private enum TeluguPart : byte { Other, Consonant, IndependentVowel, Placeholder, Symbol, Halant, Nukta, ZWJ, ZWNJ, Vowel, Sign, Accent }
    private enum TeluguSyllable : byte { Other, Standard, Broken }

    private static TeluguPart TeluguCategory(int scalar) => scalar switch
    {
        >= 0x0c15 and <= 0x0c28 or >= 0x0c2a and <= 0x0c39 or >= 0x0c58 and <= 0x0c5a or 0x0c5d => TeluguPart.Consonant,
        >= 0x0c05 and <= 0x0c0c or >= 0x0c0e and <= 0x0c10 or >= 0x0c12 and <= 0x0c14 or 0x0c60 or 0x0c61 => TeluguPart.IndependentVowel,
        >= 0x0c66 and <= 0x0c6f or 0x25cc or 0x2d or 0xa0 or 0x2015 or 0x2022 or >= 0x25fb and <= 0x25fe => TeluguPart.Placeholder,
        0x0c3d => TeluguPart.Symbol,
        TeluguVirama => TeluguPart.Halant,
        0x0c3c => TeluguPart.Nukta,
        0x200d => TeluguPart.ZWJ,
        0x200c => TeluguPart.ZWNJ,
        >= 0x0c3e and <= 0x0c44 or >= 0x0c46 and <= 0x0c48 or >= 0x0c4a and <= 0x0c4c or 0x0c55 or 0x0c56 or 0x0c62 or 0x0c63 => TeluguPart.Vowel,
        >= 0x0c00 and <= 0x0c04 => TeluguPart.Sign,
        0x0951 or 0x0952 or >= 0x1cd0 and <= 0x1cd2 or >= 0x1cd4 and <= 0x1ce1 => TeluguPart.Accent,
        _ => TeluguPart.Other
    };

    private static bool TeluguJoiner(TeluguPart part) => part is TeluguPart.ZWJ or TeluguPart.ZWNJ;
    private static bool TeluguBase(TeluguPart part) => part is TeluguPart.Consonant or TeluguPart.IndependentVowel or TeluguPart.Placeholder;
    private static bool TeluguLigated(ShapedGlyph glyph) => glyph.ComponentCount > 1 && !glyph.Multiplied;

    private static int TeluguSyllableEnd(TeluguPart[] parts, int[] afterJoiners, int start, out TeluguSyllable kind)
    {
        TeluguPart first = parts[start];
        kind = TeluguBase(first) ? TeluguSyllable.Standard : TeluguSyllable.Broken;
        int cursor = start;
        void Eat(TeluguPart part) { if (parts[cursor] == part) cursor++; }
        void EatNuktas() { Eat(TeluguPart.Nukta); Eat(TeluguPart.Nukta); }
        void EatSignTail()
        {
            if (TeluguJoiner(parts[cursor]) && parts[cursor + 1] == TeluguPart.Sign) cursor++;
            if (parts[cursor] == TeluguPart.Sign)
            {
                cursor++;
                Eat(TeluguPart.Sign);
                Eat(TeluguPart.ZWNJ);
            }
            while (parts[cursor] == TeluguPart.Accent) cursor++;
        }

        if (first == TeluguPart.Symbol)
        {
            kind = TeluguSyllable.Other;
            cursor++;
            Eat(TeluguPart.Nukta);
            EatSignTail();
            return cursor;
        }
        if (kind == TeluguSyllable.Standard)
        {
            cursor++;
            if (first == TeluguPart.Consonant) Eat(TeluguPart.ZWJ);
        }
        EatNuktas();

        // A final virama terminates the spellable consonant chain. ZWNJ
        // following that virama explicitly ends the conjunct.
        bool finalHalant = false;
        while (true)
        {
            int virama = TeluguJoiner(parts[cursor]) ? cursor + 1 : cursor;
            if (parts[virama] != TeluguPart.Halant) break;
            cursor = virama + 1;
            finalHalant = true;
            if (parts[cursor] == TeluguPart.ZWNJ) { cursor++; break; }
            if (parts[cursor] == TeluguPart.ZWJ) { cursor++; Eat(TeluguPart.Nukta); }
            if (parts[cursor] != TeluguPart.Consonant) break;
            finalHalant = false;
            cursor++;
            Eat(TeluguPart.ZWJ);
            EatNuktas();
        }
        if (!finalHalant)
        {
            while (parts[afterJoiners[cursor]] == TeluguPart.Vowel)
            {
                cursor = afterJoiners[cursor] + 1;
                Eat(TeluguPart.Nukta);
                Eat(TeluguPart.Halant);
            }
        }
        EatSignTail();
        if (first == TeluguPart.IndependentVowel && cursor == start + 1) Eat(TeluguPart.ZWJ);
        if (cursor > start) return cursor;
        kind = TeluguSyllable.Other;
        return start + 1;
    }

    private static List<TeluguSyllable> FindTeluguSyllables(List<ShapedGlyph> glyphs)
    {
        // Two sentinel entries allow the grammar to look past a trailing joiner.
        var parts = new TeluguPart[glyphs.Count + 2];
        var afterJoiners = new int[glyphs.Count + 1];
        afterJoiners[^1] = glyphs.Count;
        for (int i = glyphs.Count - 1; i >= 0; i--)
        {
            parts[i] = TeluguCategory(glyphs[i].Scalar);
            afterJoiners[i] = TeluguJoiner(parts[i]) ? afterJoiners[i + 1] : i;
        }
        var syllables = new List<TeluguSyllable>();
        for (int start = 0; start < glyphs.Count;)
        {
            int end = TeluguSyllableEnd(parts, afterJoiners, start, out var kind);
            for (int i = start; i < end; i++) glyphs[i].Syllable = syllables.Count;
            syllables.Add(kind);
            start = end;
        }
        return syllables;
    }

    private static UniversalShaper.UseSyllablePart TeluguUseCategory(int scalar) => scalar switch
    {
        0x0020 or 0x25cc => UniversalShaper.UseCommonCategory(scalar),
        0x0c5d => UniversalShaper.UseSyllablePart.Symbol,
        0x0c3d or >= 0x0c66 and <= 0x0c6f => UniversalShaper.UseSyllablePart.Base,
        0x0c41 or 0x0c42 or 0x0c43 or 0x0c44 => UniversalShaper.UseSyllablePart.VowelRight,
        0x0c56 or 0x0c62 or 0x0c63 => UniversalShaper.UseSyllablePart.VowelBelow,
        0x0c00 or 0x0c04 => UniversalShaper.UseSyllablePart.SignAbove,
        _ => TeluguCategory(scalar) switch
        {
            TeluguPart.Consonant or TeluguPart.IndependentVowel => UniversalShaper.UseSyllablePart.Base,
            TeluguPart.Placeholder => UniversalShaper.UseSyllablePart.Placeholder,
            TeluguPart.Nukta => UniversalShaper.UseSyllablePart.Nukta,
            TeluguPart.Halant => UniversalShaper.UseSyllablePart.Halant,
            TeluguPart.Vowel => UniversalShaper.UseSyllablePart.VowelAbove,
            TeluguPart.Sign => UniversalShaper.UseSyllablePart.SignRight,
            TeluguPart.Accent => UniversalShaper.UseSyllablePart.SignAbove,
            _ => UniversalShaper.UseCommonCategory(scalar)
        }
    };

    private static void SplitTeluguAi(List<ShapedGlyph> glyphs, FontFace face)
    {
        int first = face.FindGlyph(0x0c46), last = face.FindGlyph(0x0c56);
        if (first == 0 || last == 0) return;
        List<ShapedGlyph> result = null;
        for (int i = 0; i < glyphs.Count; i++)
        {
            var glyph = glyphs[i];
            if (glyph.Scalar == 0x0c48)
            {
                result ??= glyphs.GetRange(0, i);
                result.Add(new(first, 0x0c46, glyph.Start, glyph.End));
                glyph.Id = last;
                glyph.Scalar = 0x0c56;
            }
            result?.Add(glyph);
        }
        if (result == null) return;
        glyphs.Clear();
        glyphs.AddRange(result);
    }

    internal static Dictionary<int, (int Start, int End)> ShapeTelugu(ScriptOptions options, List<ShapedGlyph> glyphs, FontFace face, string script,
        bool? horizontalRtl, TextFeatureSlice ranges)
    {
        SplitTeluguAi(glyphs, face);
        if (script == "tel3") return UniversalShaper.ShapeUse(options, glyphs, face, script, horizontalRtl, ranges, TeluguUseCategory);

        var syllables = FindTeluguSyllables(glyphs);
        var shaper = new OpenTypeShaper(face.Tables, script, options.Language, false, glyphs, options.Features, ranges: ranges) { WithinSyllable = true };
        SubstitutionPlan.StartSubstitution(shaper, script, horizontalRtl);
        shaper.ApplyMaskedStage(TeluguLocalization);
        bool legacy = shaper.SelectedScript == "telu";
        int dottedCircle = face.FindGlyph(0x25cc), virama = face.FindGlyph(TeluguVirama);
        var positions = new Dictionary<int, TeluguPosition>();
        var result = new List<ShapedGlyph>(glyphs.Count);
        var syllable = new List<ShapedGlyph>();
        for (int start = 0; start < glyphs.Count;)
        {
            int end = TeluguGlyphSyllableEnd(glyphs, start);
            var first = glyphs[start];
            var kind = syllables[first.Syllable];
            syllable.Clear();
            if (kind == TeluguSyllable.Broken && dottedCircle != 0)
                syllable.Add(new(dottedCircle, 0x25cc, first.Start, first.End) { Syllable = first.Syllable });
            for (int i = start; i < end; i++) syllable.Add(glyphs[i]);
            if (kind != TeluguSyllable.Other)
                ReorderTeluguInitial(syllable, shaper, legacy, virama, positions);
            result.AddRange(syllable);
            start = end;
        }
        glyphs.Clear();
        glyphs.AddRange(result);

        foreach (string feature in SubstitutionPlan.IndicFeatures)
        {
            var form = feature switch
            {
                "half" => TeluguForm.Half,
                "blwf" or "abvf" or "pstf" => TeluguForm.Post,
                "rphf" => TeluguForm.Reph,
                "pref" => TeluguForm.Pref,
                _ => TeluguForm.None
            };
            if (form == TeluguForm.None) shaper.Apply(feature);
            else shaper.Apply(feature, glyph => (glyph.TeluguForm & form) != 0, constrainInput: true);
        }

        for (int start = 0; start < glyphs.Count;)
        {
            int end = TeluguGlyphSyllableEnd(glyphs, start);
            ReorderTeluguFinal(glyphs, start, end);
            start = end;
        }
        shaper.ApplyPresentation(SubstitutionPlan.IndicForms, TeluguCommon, constrainForms: true);
        return SinhalaShaper.MergeIndicEditingRanges(glyphs, face, null);
    }

    private static int TeluguGlyphSyllableEnd(List<ShapedGlyph> glyphs, int start)
    {
        int end = start + 1;
        while (end < glyphs.Count && glyphs[end].Syllable == glyphs[start].Syllable) end++;
        return end;
    }

    private static void ReorderTeluguInitial(List<ShapedGlyph> syllable, OpenTypeShaper shaper, bool legacy, int virama,
        Dictionary<int, TeluguPosition> positions)
    {
        TeluguPart At(int i) => TeluguCategory(syllable[i].Scalar);
        bool Pair(string tag, int consonant) => shaper.WouldSubstitute(tag, virama, consonant, !legacy) ||
            shaper.WouldSubstitute(tag, consonant, virama, !legacy);
        for (int i = 0; i < syllable.Count; i++)
        {
            var glyph = syllable[i];
            if (TeluguBase(At(i)))
            {
                if (!positions.TryGetValue(glyph.Id, out var position))
                {
                    position = Pair("blwf", glyph.Id) || Pair("vatu", glyph.Id) ? TeluguPosition.Below :
                        Pair("pstf", glyph.Id) || Pair("pref", glyph.Id) ? TeluguPosition.Post : TeluguPosition.Base;
                    positions.Add(glyph.Id, position);
                }
                glyph.TeluguPosition = position;
            }
            else if (At(i) == TeluguPart.Vowel)
                glyph.TeluguPosition = glyph.Scalar is 0x0c43 or 0x0c44 ? TeluguPosition.AfterSubscript : TeluguPosition.BeforeSubscript;
            else if (At(i) is TeluguPart.Sign or TeluguPart.Accent) glyph.TeluguPosition = TeluguPosition.Sign;
        }

        bool reph = syllable.Count >= 3 && syllable[0].Scalar == TeluguRa && At(1) == TeluguPart.Halant && At(2) == TeluguPart.ZWJ &&
            (shaper.WouldSubstitute("rphf", syllable[0].Id, syllable[1].Id, !legacy) ||
             shaper.WouldSubstitute("rphf", [syllable[0].Id, syllable[1].Id, syllable[2].Id], !legacy));
        int limit = reph ? 3 : 0;
        while (reph && limit < syllable.Count && TeluguJoiner(At(limit))) limit++;
        int main = reph ? 0 : syllable.Count;
        bool seenBelow = false;
        for (int i = syllable.Count - 1; i >= limit; i--)
        {
            if (TeluguBase(At(i)))
            {
                main = i;
                var position = syllable[i].TeluguPosition;
                if (position != TeluguPosition.Below && (position != TeluguPosition.Post || seenBelow)) break;
                seenBelow |= position == TeluguPosition.Below;
            }
            else if (i > 0 && At(i) == TeluguPart.ZWJ && At(i - 1) == TeluguPart.Halant) break;
        }
        for (int i = 0; i < main; i++)
            if (syllable[i].TeluguPosition > TeluguPosition.BeforeBase) syllable[i].TeluguPosition = TeluguPosition.BeforeBase;
        if (main < syllable.Count) syllable[main].TeluguPosition = TeluguPosition.Base;
        if (reph) syllable[0].TeluguPosition = TeluguPosition.Reph;

        // Legacy below-base lookups take consonant, virama.
        if (legacy)
            for (int i = main + 1; i < syllable.Count; i++)
                if (At(i) == TeluguPart.Halant)
                {
                    int last = syllable.FindLastIndex(glyph => TeluguBase(TeluguCategory(glyph.Scalar)));
                    if (last > i) MoveTeluguGlyph(syllable, i, last);
                    break;
                }

        var preceding = TeluguPosition.None;
        for (int i = 0; i < syllable.Count; i++)
        {
            var part = At(i);
            if (TeluguJoiner(part) || part is TeluguPart.Halant or TeluguPart.Nukta)
                syllable[i].TeluguPosition = preceding;
            else if (syllable[i].TeluguPosition != TeluguPosition.Sign)
                preceding = syllable[i].TeluguPosition;
        }
        int lastBase = main;
        for (int i = main + 1; i < syllable.Count; i++)
        {
            if (TeluguBase(At(i)))
            {
                for (int j = lastBase + 1; j < i; j++)
                    if (syllable[j].TeluguPosition < TeluguPosition.Sign) syllable[j].TeluguPosition = syllable[i].TeluguPosition;
                lastBase = i;
            }
            else if (At(i) == TeluguPart.Vowel) lastBase = i;
        }

        var sorted = syllable.OrderBy(g => g.TeluguPosition).ToArray();
        syllable.Clear();
        syllable.AddRange(sorted);
        main = syllable.FindIndex(glyph => glyph.TeluguPosition == TeluguPosition.Base);
        if (main < 0) main = syllable.Count;
        for (int i = 0; i < syllable.Count; i++)
        {
            if (i < main) syllable[i].TeluguForm |= TeluguForm.Half;
            if (i > main) syllable[i].TeluguForm |= TeluguForm.Post;
            if (syllable[i].TeluguPosition == TeluguPosition.Reph) syllable[i].TeluguForm |= TeluguForm.Reph;
            if (At(i) != TeluguPart.ZWNJ) continue;
            for (int j = i - 1; j >= 0; j--)
            {
                syllable[j].TeluguForm &= ~TeluguForm.Half;
                if (TeluguBase(At(j))) break;
            }
        }
        for (int i = main + 1; i + 1 < syllable.Count; i++)
            if (shaper.WouldSubstitute("pref", syllable[i].Id, syllable[i + 1].Id, !legacy))
            {
                syllable[i].TeluguForm |= TeluguForm.Pref;
                syllable[i + 1].TeluguForm |= TeluguForm.Pref;
                break;
            }
    }

    private static void MoveTeluguGlyph(List<ShapedGlyph> glyphs, int from, int to)
    {
#if NETSTANDARD2_1
        BclCompat.MoveListItem(glyphs, from, to);
#else
        var span = CollectionsMarshal.AsSpan(glyphs);
        var glyph = span[from];
        if (from < to) span[(from + 1)..(to + 1)].CopyTo(span[from..]);
        else span[to..from].CopyTo(span[(to + 1)..]);
        span[to] = glyph;
#endif
    }

    private static void ReorderTeluguFinal(List<ShapedGlyph> glyphs, int start, int end)
    {
        TeluguPart At(int i) => TeluguCategory(glyphs[i].Scalar);
        bool Halant(int i) => At(i) == TeluguPart.Halant && glyphs[i].ComponentCount == 1;
        int main = start;
        while (main < end && glyphs[main].TeluguPosition < TeluguPosition.Base) main++;
        int pref = main + 1;
        while (pref < end && (glyphs[pref].TeluguForm & TeluguForm.Pref) == 0) pref++;
        if (pref < end && !TeluguLigated(glyphs[pref]))
        {
            main = pref;
            while (main < end && Halant(main)) main++;
            pref = end;
        }
        if (main < end && main > start && glyphs[main].TeluguPosition > TeluguPosition.Base) main--;
        while (main < end && main > start && (Halant(main) || At(main) == TeluguPart.Nukta)) main--;
        if (start + 1 < end && glyphs[start].TeluguPosition == TeluguPosition.Reph && TeluguLigated(glyphs[start]))
        {
            int target = start + 1;
            while (target < main && !Halant(target)) target++;
            if (target < main)
            {
                if (target + 1 < main && TeluguJoiner(At(target + 1))) target++;
            }
            else
            {
                target = end - 1;
                while (target > start && glyphs[target].TeluguPosition == TeluguPosition.Sign) target--;
                if (Halant(target))
                    for (int i = main + 1; i < target; i++)
                        if (At(i) == TeluguPart.Vowel) { target--; break; }
            }
            MoveTeluguGlyph(glyphs, start, target);
            if (main <= target && main > start) main--;
            if (pref <= target) pref--;
        }
        if (pref >= end) return;
        int destination = main;
        while (destination > start && !Halant(destination - 1) && At(destination - 1) != TeluguPart.Vowel) destination--;
        if (destination > start && Halant(destination - 1) && destination < end && TeluguJoiner(At(destination))) destination++;
        MoveTeluguGlyph(glyphs, pref, destination);
    }
}
