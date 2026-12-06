using System.Runtime.InteropServices;

namespace WindEngine;

internal enum SinhalaPart : byte
{
    Other, Base, Placeholder, Space, Joiner, NonJoiner, Halant,
    VowelLeft, VowelAbove, VowelBelow, VowelRight, SignAbove, SignRight, Reph
}

internal sealed partial class StbFontRun
{
    private static readonly string[] SinhalaInitial = ["locl", "ccmp", "nukt", "akhn"];
    private static readonly string[] SinhalaBasic = ["rkrf", "abvf", "blwf", "half", "pstf", "vatu", "cjct"];
    private static readonly string[] SinhalaJoining = ["isol", "init", "medi", "fina"];

    // Sinhala categories used by the Universal Shaping Engine.
    private static SinhalaPart SinhalaCategory(int scalar) => scalar switch
    {
        >= 0x0d85 and <= 0x0d96 or >= 0x0d9a and <= 0x0db1 or >= 0x0db3 and <= 0x0dbb or 0x0dbd
            or >= 0x0dc0 and <= 0x0dc6 or >= 0x0de6 and <= 0x0def or >= 0x111e1 and <= 0x111f4 or 0x25cc => SinhalaPart.Base,
        0x2d or 0x00a0 or 0x2015 or 0x2022 or >= 0x25fb and <= 0x25fe => SinhalaPart.Placeholder,
        0x0020 => SinhalaPart.Space,
        0x034f or 0x200d or >= 0xfe00 and <= 0xfe0f or >= 0xe0100 and <= 0xe01ef => SinhalaPart.Joiner,
        0x200c => SinhalaPart.NonJoiner,
        0x0dca => SinhalaPart.Halant,
        >= 0x0dd9 and <= 0x0dde => SinhalaPart.VowelLeft,
        0x0dd2 or 0x0dd3 => SinhalaPart.VowelAbove,
        0x0dd4 or 0x0dd6 => SinhalaPart.VowelBelow,
        >= 0x0dcf and <= 0x0dd1 or 0x0dd8 or 0x0ddf or 0x0df2 or 0x0df3 => SinhalaPart.VowelRight,
        0x0d81 => SinhalaPart.SignAbove,
        0x0d82 or 0x0d83 => SinhalaPart.SignRight,
        _ => SinhalaPart.Other
    };

    private static void SplitSinhalaVowels(List<ShapedGlyph> glyphs, StbFontFace face)
    {
        List<ShapedGlyph> expanded = null;
        for (int i = 0; i < glyphs.Count; i++)
        {
            var glyph = glyphs[i];
            int right = glyph.Scalar switch
            {
                0x0dda => 0x0dca,
                0x0ddc => 0x0dcf,
                0x0ddd => 0x0dca,
                0x0dde => 0x0ddf,
                _ => 0
            };
            if (right != 0)
            {
                bool longO = glyph.Scalar == 0x0ddd;
                int left = 0x0dd9, leftId = face.FindGlyph(left), rightId = face.FindGlyph(right);
                int middleId = longO ? face.FindGlyph(0x0dcf) : 0;
                if (longO && (middleId == 0 || leftId == 0))
                {
                    // A font can encode the short split vowel as a single glyph.
                    left = 0x0ddc;
                    leftId = face.FindGlyph(left);
                    middleId = 0;
                }
                if (leftId != 0 && rightId != 0)
                {
                    expanded ??= glyphs.GetRange(0, i);
                    expanded.Add(new(leftId, left, glyph.Start, glyph.End));
                    if (middleId != 0) expanded.Add(new(middleId, 0x0dcf, glyph.Start, glyph.End));
                    glyph.Id = rightId;
                    glyph.Scalar = right;
                }
            }
            expanded?.Add(glyph);
        }
        if (expanded != null)
        {
            glyphs.Clear();
            glyphs.AddRange(expanded);
        }
    }

    private static HashSet<int> FindSinhalaSyllables(List<ShapedGlyph> glyphs)
    {
        // Joiners stay in the GSUB input. The orthographic parser ignores ZWJ
        // and treats ZWNJ as a boundary except directly before a mark.
        var positions = new int[glyphs.Count];
        int first = positions.Length;
        bool nextIsMark = false;
        for (int i = glyphs.Count - 1; i >= 0; i--)
        {
            var part = SinhalaCategory(glyphs[i].Scalar);
            if (part == SinhalaPart.Joiner) continue;
            if (part != SinhalaPart.NonJoiner || !nextIsMark) positions[--first] = i;
            nextIsMark = UnicodeTextData.Category(glyphs[i].Scalar) is 1 or 2;
        }

        var broken = new HashSet<int>();
        SinhalaPart At(int pos) => pos < positions.Length ? SinhalaCategory(glyphs[positions[pos]].Scalar) : SinhalaPart.Other;
        int previous = -1;
        for (int start = first, syllable = 1; start < positions.Length; syllable++)
        {
            var initial = At(start);
            bool standard = initial is SinhalaPart.Base or SinhalaPart.Placeholder;
            bool symbol = initial == SinhalaPart.Other;
            int end = start + (standard || symbol ? 1 : 0);
            if (initial is not (SinhalaPart.Space or SinhalaPart.NonJoiner))
            {
                while (At(end) == SinhalaPart.Halant && At(end + 1) == SinhalaPart.Base) end += 2;
                for (var vowel = SinhalaPart.VowelLeft; vowel <= SinhalaPart.VowelRight; vowel++)
                    while (At(end) == vowel) end++;
                if (At(end) == SinhalaPart.Halant) end++;
                while (At(end) == SinhalaPart.SignAbove) end++;
                while (At(end) == SinhalaPart.SignRight) end++;
            }
            bool missingBase = !standard && !symbol && end > start;
            if (missingBase) broken.Add(syllable);
            end = Math.Max(end, start + 1);
            if ((standard || symbol || missingBase) && At(end) == SinhalaPart.NonJoiner) end++;

            int firstGlyph = positions[start];
            int after = end < positions.Length ? positions[end] : glyphs.Count;
            bool joining = initial == SinhalaPart.Base || missingBase;
            string form = null;
            if (joining)
            {
                form = previous < 0 ? "isol" : "fina";
                if (previous >= 0)
                {
                    string previousForm = glyphs[previous].ShapingForm == "fina" ? "medi" : "init";
                    for (int i = previous; i < firstGlyph; i++) glyphs[i].ShapingForm = previousForm;
                }
            }
            bool hasNonJoiner = false;
            for (int i = firstGlyph; i < after; i++)
            {
                glyphs[i].Syllable = syllable;
                glyphs[i].RephCandidate = i - firstGlyph < 3;
                glyphs[i].ShapingForm = form;
                hasNonJoiner |= glyphs[i].Scalar == 0x200c;
            }
            previous = joining && !hasNonJoiner ? firstGlyph : -1;
            start = end;
        }
        return broken;
    }

    private static void RecordSinhalaForm(List<ShapedGlyph> glyphs, SinhalaPart form)
    {
        int marked = -1;
        foreach (var glyph in glyphs)
        {
            if (glyph.Substituted && glyph.Syllable != marked)
            {
                glyph.SinhalaForm = form;
                marked = glyph.Syllable;
            }
            glyph.Substituted = false;
        }
    }

    private Dictionary<int, (int Start, int End)> ShapeSinhala(List<ShapedGlyph> glyphs, StbFontFace face, string language,
        bool? horizontalRtl, TextFeatureSlice ranges)
    {
        SplitSinhalaVowels(glyphs, face);
        var broken = FindSinhalaSyllables(glyphs);
        var shaper = new OpenTypeShaper(face.Tables, "sinh", language, false, glyphs, Features, ranges: ranges) { WithinSyllable = true };
        StartSubstitution(shaper, "sinh", horizontalRtl);
        shaper.ApplyMaskedStage(SinhalaInitial);
        shaper.RecordSubstitutions = true;
        shaper.Apply("rphf");
        RecordSinhalaForm(glyphs, SinhalaPart.Reph);
        shaper.Apply("pref");
        RecordSinhalaForm(glyphs, SinhalaPart.VowelLeft);
        shaper.RecordSubstitutions = false;
        shaper.ApplyMaskedStage(SinhalaBasic);

        var reordered = ReorderSinhala(glyphs, broken, face.FindGlyph(0x25cc));
        shaper.WithinSyllable = false;
        shaper.ApplyMaskedStage(SinhalaJoining);
        shaper.ApplyPresentation(IndicForms, CommonFeatures);
        return MergeSinhalaEditingRanges(glyphs, face, reordered);
    }

    private static Dictionary<int, (int Start, int End)> ReorderSinhala(List<ShapedGlyph> glyphs, HashSet<int> broken, int dottedCircle)
    {
        Dictionary<int, (int Start, int End)> reordered = null;
        var result = new List<ShapedGlyph>(glyphs.Count);
        SinhalaPart Part(ShapedGlyph glyph) => glyph.SinhalaForm != SinhalaPart.Other ? glyph.SinhalaForm : SinhalaCategory(glyph.Scalar);
        SinhalaPart At(int i) => Part(result[i]);
        bool HalantAt(int i) => At(i) == SinhalaPart.Halant && result[i].ComponentCount == 1;
        for (int first = 0; first < glyphs.Count;)
        {
            var firstGlyph = glyphs[first];
            int syllable = firstGlyph.Syllable, start = result.Count, after = first;
            int sourceEnd = firstGlyph.End;
            if (dottedCircle != 0 && broken.Contains(syllable))
            {
                if (Part(firstGlyph) == SinhalaPart.Reph) result.Add(glyphs[after++]);
                result.Add(new(dottedCircle, 0x25cc, firstGlyph.Start, firstGlyph.End)
                    { Syllable = syllable, ShapingForm = firstGlyph.ShapingForm });
            }
            while (after < glyphs.Count && glyphs[after].Syllable == syllable)
            {
                sourceEnd = Math.Max(sourceEnd, glyphs[after].End);
                result.Add(glyphs[after++]);
            }
            int end = result.Count;
            void Move(int from, int to)
            {
                if (from == to) return;
                if (result[from].Start != result[to].Start) (reordered ??= [])[syllable] = (firstGlyph.Start, sourceEnd);
                var span = CollectionsMarshal.AsSpan(result);
                var glyph = span[from];
                if (from < to) span[(from + 1)..(to + 1)].CopyTo(span[from..]);
                else span[to..from].CopyTo(span[(to + 1)..]);
                span[to] = glyph;
            }
            if (At(start) == SinhalaPart.Reph)
            {
                int afterBase = start + 1;
                while (afterBase < end && !HalantAt(afterBase) && At(afterBase) is not (>= SinhalaPart.VowelLeft and <= SinhalaPart.SignRight))
                    afterBase++;
                Move(start, afterBase - 1);
            }
            int front = start;
            for (int i = start; i < end; i++)
            {
                if (HalantAt(i)) front = i + 1;
                else if (At(i) == SinhalaPart.VowelLeft && result[i].ExpansionIndex == 0) Move(i, front);
            }
            first = after;
        }
        glyphs.Clear();
        glyphs.AddRange(result);
        return reordered;
    }

    private static Dictionary<int, (int Start, int End)> MergeSinhalaEditingRanges(List<ShapedGlyph> glyphs, StbFontFace face,
        Dictionary<int, (int Start, int End)> reordered)
    {
        // A conjunct can consume part of an editing grapheme and its neighbor.
        // For example, the yansaya can consume the al-lakuna and ZWJ from the
        // first cell while leaving that cell's consonant as a separate glyph.
        for (int start = 0; start < glyphs.Count;)
        {
            int end = start + 1, syllable = glyphs[start].Syllable;
            while (end < glyphs.Count && glyphs[end].Syllable == syllable) end++;
            if (end - start > 1 && reordered?.ContainsKey(syllable) != true)
            {
                int sourceStart = glyphs[start].Start, sourceEnd = glyphs[start].End;
                (int Start, int End)? previous = null;
                bool overlaps = false;
                for (int i = start; i < end; i++)
                {
                    var glyph = glyphs[i];
                    if (UnicodeTextData.DefaultIgnorable(glyph.Scalar) && (glyph.Id == 0 || glyph.Id == face.FindGlyph(glyph.Scalar))) continue;
                    var range = (glyph.Start, glyph.End);
                    overlaps |= previous is { } prior && prior != range && range.Start < prior.End;
                    previous = range;
                    sourceStart = Math.Min(sourceStart, range.Start);
                    sourceEnd = Math.Max(sourceEnd, range.End);
                }
                if (overlaps) (reordered ??= [])[syllable] = (sourceStart, sourceEnd);
            }
            start = end;
        }
        return reordered;
    }
}
