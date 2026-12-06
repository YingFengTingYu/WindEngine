using System.Text;

namespace WindEngine;

internal sealed partial class StbFontRun
{
    private sealed record Segment(int Level, int Face, string Script, List<ShapedGlyph> Glyphs)
    {
        internal Dictionary<int, (int Start, int End)> Reordered { get; set; }
        internal List<PresentationRequest> Requests { get; set; }
    }

    private readonly record struct PresentationRequest(int Start, bool TextOnly) : IComparable<PresentationRequest>
    {
        public int CompareTo(PresentationRequest other) => Start.CompareTo(other.Start);
    }

    internal StbTextLayout Shape(string text, int lineSpacing, bool cache, bool? rightToLeft = null, float advanceReduction = 0, TextFeatureSlice ranges = default)
    {
        lock (data.SyncRoot)
        {
            ObjectDisposedException.ThrowIf(!IsValid, this);
            cache &= ranges.Empty && text.Length <= 4096;
            var key = (text, lineSpacing, rightToLeft, advanceReduction);
            if (cache && layouts.TryGetValue(key, out var existing)) return existing;
            var output = new List<StbGlyphPosition>();
            var cells = new List<TextCell>();
            float width = 0, y = 0;
            int pendingContextStart = int.MaxValue;
            for (int start = 0; start < text.Length;)
            {
                int end = start;
                while (end < text.Length && !TextLineBreaker.IsHardBreak(text[end])) end++;
                if (end > start) width = Math.Max(width, ShapeLine(text[start..end], start, y, output, cells,
                    out pendingContextStart, rightToLeft: rightToLeft, advanceReduction: advanceReduction, ranges: ranges));
                if (end == text.Length) break;
                pendingContextStart = int.MaxValue;
                start = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
                y += LineHeight + lineSpacing;
            }
            var result = new StbTextLayout(output.ToArray(), output.Count, width, cells.ToArray(), pendingContextStart);
            if (cache)
            {
                if (layouts.Count >= 512) layouts.Clear();
                layouts[key] = result;
            }
            return result;
        }
    }

    private int FaceFor(string original, string script, bool? horizontalRtl, bool preserveVariation, out string cluster, out bool partial,
        out bool verifyPresentation, TextFeatureSlice ranges, int start, HashSet<(int Start, int Face)> rejected)
    {
        // A cmap variation mapping is keyed by the actual input scalar and
        // selector. Canonical composition can silently replace that key.
        string canonical = preserveVariation ? original : UnicodeTextData.Canonical(original);
        bool textOnly = canonical.Contains('\ufe0e');
        bool color = !textOnly && PrefersColor(canonical);
        if (preserveVariation && HasExplicitFontVariant(canonical))
        {
            int exact = FindFace(canonical, color, textOnly, script, horizontalRtl, out cluster, out verifyPresentation,
                ranges: ranges, start: start, rejected: rejected, hasSelectors: true, requireVariant: true);
            if (exact >= 0)
            {
                partial = false;
                return exact;
            }
        }
        int selected = FindFace(canonical, color, textOnly, script, horizontalRtl, out cluster, out verifyPresentation,
            preserveVariation ? null : original, ranges, start, rejected, hasSelectors: preserveVariation);
        partial = selected < 0;
        if (!partial) return selected;
        cluster = preserveVariation ? original : UnicodeTextData.Canonical(canonical, compose: false);
        Font.DecodeRune(cluster, out int units);
        return Math.Max(0, FindFace(cluster[..units], color, textOnly, script, horizontalRtl, out _, out _, ranges: ranges));
    }

    private static bool PrefersColor(ReadOnlySpan<char> cluster)
    {
        foreach (Rune rune in cluster.EnumerateRunes())
            if (rune.Value is 0xfe0f or 0x20e3 || UnicodeTextData.EmojiPresentation(rune.Value)) return true;
        return false;
    }

    private int FindFace(string cluster, bool preferColor, bool textOnly, string script, bool? horizontalRtl,
        out string rendering, out bool verifyPresentation, string original = null, TextFeatureSlice ranges = default,
        int start = -1, HashSet<(int Start, int Face)> rejected = null, bool hasSelectors = false, bool requireVariant = false)
    {
        string decomposed = null;
        bool Match(StbFontFace face, out string value)
        {
            value = cluster;
            if (Covers(face, cluster, hasSelectors, requireVariant)) return true;
            if (original == null) return false;
            decomposed ??= UnicodeTextData.Canonical(cluster, compose: false);
            value = decomposed;
            if (decomposed != cluster && Covers(face, decomposed)) return true;
            value = original;
            return original != cluster && original != decomposed && Covers(face, original);
        }
        rendering = cluster;
        verifyPresentation = false;
        for (int pass = preferColor ? 0 : 1; pass < 2; pass++)
        {
            for (int f = 0; f < primaryCount; f++)
            {
                var face = faces[f];
                bool color = face.Bitmaps?.HasColor == true || face.Svg != null || !face.Tables["COLR"].Empty;
                if (pass == 0 && !color) continue;
                if (!Match(face, out rendering)) continue;
                if (!color || pass == 1 && !textOnly) return f;
                if (start < 0)
                {
                    if (HasPresentation(face, rendering, Pixels * GetSourceScale(f), textOnly, script, horizontalRtl, ranges)) return f;
                }
                else if (rejected?.Contains((start, f)) != true)
                {
                    verifyPresentation = true;
                    return f;
                }
            }
            if (Fallbacks == null) continue;
            for (int slot = 0; slot < FontFallbackChain.Count; slot++)
            {
                if ((slot == FontFallbackChain.ColorSlot) != (pass == 0)) continue;
                // Selectors can use surrogate pairs without needing a supplementary glyph.
                if (slot == FontFallbackChain.UpperSlot && !HasSupplementaryGlyph(cluster) &&
                    !HasSupplementaryGlyph(original) && !HasSupplementaryGlyph(decomposed)) continue;
                int index = primaryCount + slot;
                var probe = faces[index] ?? (requireVariant ? Fallbacks.Measurement?.Get(slot) : null);
                if (probe == null) probe = faces[index] = Fallbacks.Get(slot);
                if (!Match(probe, out rendering)) continue;
                var face = faces[index] ??= Fallbacks.Get(slot);
                if (face == probe || Match(face, out rendering)) return index;
            }
        }
        return -1;
    }

    private static bool HasSupplementaryGlyph(ReadOnlySpan<char> text)
    {
        if (!text.ContainsAnyInRange('\ud800', '\udbff')) return false;
        foreach (var rune in text.EnumerateRunes())
            if (rune.Value > 0xffff && !UnicodeTextData.DefaultIgnorable(rune.Value)) return true;
        return false;
    }

    private static bool Covers(StbFontFace face, ReadOnlySpan<char> cluster, bool hasSelectors = false, bool requireVariant = false)
    {
        var runes = cluster.EnumerateRunes();
        while (runes.MoveNext())
        {
            int scalar = runes.Current.Value;
            if (UnicodeTextData.DefaultIgnorable(scalar)) continue;
            if (hasSelectors)
            {
                var next = runes;
                if (next.MoveNext() && IsFontVariationSelector(next.Current.Value))
                {
                    int selector = next.Current.Value;
                    if (face.FindVariationGlyph(scalar, selector) != 0)
                    {
                        runes = next;
                        continue;
                    }
                    if (requireVariant && IsExplicitFontVariantSelector(selector)) return false;
                }
            }
            if (face.FindGlyph(scalar) == 0) return false;
        }
        return true;
    }

    private bool HasPresentation(StbFontFace face, string cluster, float pixels, bool textOnly, string script, bool? horizontalRtl, TextFeatureSlice ranges)
    {
        var glyphs = new List<ShapedGlyph>();
        bool hasVariation = HasFontVariationSelector(cluster);
        int precedingScalar = -1;
        foreach (var rune in cluster.EnumerateRunes())
        {
            int previousScalar = precedingScalar;
            precedingScalar = rune.Value;
            if (glyphs.Count > 0 && IsFontVariationSelector(rune.Value))
            {
                var last = glyphs[^1];
                int variant = last.Scalar == previousScalar && !IsFontVariationSelector(previousScalar)
                    ? face.FindVariationGlyph(previousScalar, rune.Value) : 0;
                if (variant != 0) { last.Id = variant; continue; }
                if (face.FindGlyph(rune.Value) == 0) continue;
            }
            int mapped = horizontalRtl == true ? UnicodeTextData.Mirror(rune.Value) : rune.Value;
            int id = face.FindGlyph(mapped);
            bool mirrored = mapped != rune.Value && id != 0;
            if (mapped != rune.Value && id == 0) id = face.FindGlyph(rune.Value);
            glyphs.Add(new(id, rune.Value, 0, cluster.Length) { UnicodeMirrored = mirrored, HasVariationSelector = hasVariation });
        }
        if (glyphs.Count > 0) ShapeGlyphs(glyphs, face, ResolveScript(face, script, horizontalRtl), horizontalRtl, ranges);
        float ppem = pixels / StbFontData.Resolution;
        bool vertical = !horizontalRtl.HasValue;
        return glyphs.Where(g => !IsHiddenIgnorable(face, g))
            .All(g => textOnly ? face.HasTextGlyph(g.Id, ppem, vertical) : face.HasColor(g.Id, pixels, vertical, ppem));
    }

    private static bool IsHiddenIgnorable(StbFontFace face, ShapedGlyph glyph) =>
        glyph.ComponentCount == 1 && UnicodeTextData.DefaultIgnorable(glyph.Scalar) &&
        (glyph.Id == 0 || glyph.Id == face.FindGlyph(glyph.Scalar));

    private static string ResolveScript(StbFontFace face, string script, bool? horizontalRtl) =>
        !horizontalRtl.HasValue && script == "DFLT" ? "hani" : face.Tables.ShapingScript(script);

    private Dictionary<int, (int Start, int End)> ShapeGlyphs(List<ShapedGlyph> glyphs, StbFontFace face,
        string script, bool? horizontalRtl, TextFeatureSlice ranges)
    {
        if (script == "hang") PrepareHangul(glyphs, face);
        Dictionary<int, (int Start, int End)> reordered = null;
        if (script == "sinh") reordered = ShapeSinhala(glyphs, face, Language, horizontalRtl, ranges);
        else if (script == "bali")
        {
            ExpandSplitVowels(glyphs, face, BalineseVowelParts);
            reordered = ShapeUse(glyphs, face, script, Language, horizontalRtl, ranges, BalineseCategory);
        }
        else if (script == "cakm")
        {
            ExpandSplitVowels(glyphs, face, ChakmaVowelParts);
            reordered = ShapeUse(glyphs, face, script, Language, horizontalRtl, ranges, ChakmaCategory);
        }
        else if (script == "gran")
        {
            ExpandSplitVowels(glyphs, face, GranthaVowelParts);
            reordered = ShapeUse(glyphs, face, script, Language, horizontalRtl, ranges, GranthaCategory);
        }
        else if (script == "tibt")
            reordered = ShapeUse(glyphs, face, script, Language, horizontalRtl, ranges, TibetanCategory, TibetanCombiningOrder);
        else if (script == "sund") reordered = ShapeUse(glyphs, face, script, Language, horizontalRtl, ranges, SundaneseCategory);
        else if (script == "java") reordered = ShapeUse(glyphs, face, script, Language, horizontalRtl, ranges, JavaneseCategory);
        else if (script is "gur2" or "gur3" or "ory2" or "ory3") reordered = ShapeIndicSyllables(glyphs, face, script, Language, horizontalRtl, ranges);
        else if (script is "knd2" or "knd3") reordered = ShapeKannada(glyphs, face, script, Language, horizontalRtl, ranges);
        else if (script is "tel2" or "tel3") reordered = ShapeTelugu(glyphs, face, script, Language, horizontalRtl, ranges);
        else if (script is "gjr2" or "gjr3") reordered = ShapeGujaratiOrMalayalam(glyphs, face, script, Language, horizontalRtl, ranges, GujaratiRules);
        else if (script is "mlm2" or "mlm3")
        {
            ExpandSplitVowels(glyphs, face, MalayalamVowelParts);
            reordered = ShapeGujaratiOrMalayalam(glyphs, face, script, Language, horizontalRtl, ranges, MalayalamRules);
        }
        else if (script is "bng2" or "mym2" or "thai" or "tml2" or "khmr") reordered = ShapeSouthAsian(glyphs, face, script, Language, horizontalRtl, ranges);
        else if (script == "lana") reordered = ShapeTaiTham(glyphs, face, horizontalRtl, ranges);
        else ApplySubstitution(glyphs, face.Tables, script, Language, horizontalRtl, ranges);
        if (!horizontalRtl.HasValue)
        {
            foreach (var glyph in glyphs) glyph.BeforeVerticalId = glyph.Id;
            var substitutions = new OpenTypeShaper(face.Tables, script, Language, false, glyphs, Features, ranges: ranges);
            if (substitutions.RequiredFeature is "vert" or "vrt2") substitutions.Apply(substitutions.RequiredFeature);
            else if (!substitutions.Apply("vrt2")) substitutions.Apply("vert");
        }
        return reordered;
    }

    private List<Segment> BuildSegments(string line, int offset, bool vertical, bool? rightToLeft, TextFeatureSlice ranges,
        HashSet<(int Start, int Face)> rejected, out List<(int Start, int Metric)> fallbackMarks)
    {
        int[] scalars = line.EnumerateRunes().Select(r => r.Value).ToArray();
        var bidi = rightToLeft.HasValue ? null : BidiParagraph.Resolve(scalars);
        int baseLevel = bidi?.BaseLevel ?? (rightToLeft == true ? 1 : 0);
        fallbackMarks = null;
        var segments = new List<Segment>();
        int scalarIndex = 0;
        string inherited = null;
        var vowelConstraints = new IndicVowelConstraints();
        foreach (var element in UnicodeBreaks.Elements(line))
        {
            int firstScalar = scalarIndex;
            string original = line.Substring(element.Start, element.Length);
            scalarIndex += original.EnumerateRunes().Count();
            int scalar = scalars[firstScalar];
            string rendering = vowelConstraints.Expand(original, scalars.AsSpan(firstScalar, scalarIndex - firstScalar));
            if (scalar == 0x00ad || Font.IsBidiControl(scalar)) continue;
            if (scalarIndex == firstScalar + 1 && UnicodeTextData.Direction(scalar) == BidiClass.BN && !ShapesBoundaryNeutral(scalar, inherited)) continue;
            int start = offset + element.Start, end = start + original.Length;
            bool constrainedVowel = !ReferenceEquals(rendering, original);
            string script = UnicodeTextData.OpenTypeScript(scalar);
            if (script == null || script == "tml2" && scalar is >= 0x0be6 and <= 0x0bf2)
                script = IndicPlaceholderScript(scalar, scalars.AsSpan(firstScalar, scalarIndex - firstScalar), inherited) ?? script;
            script ??= inherited ?? scalars.Select(UnicodeTextData.OpenTypeScript).FirstOrDefault(s => s != null) ?? "DFLT";
            int clusterLevel = bidi?.Levels[firstScalar] ?? baseLevel;
            if (clusterLevel < 0) clusterLevel = segments.Count > 0 ? segments[^1].Level : baseLevel;
            bool? clusterRtl = vertical ? null : (clusterLevel & 1) != 0;
            bool hasVariation = HasFontVariationSelector(original);
            int face = FaceFor(rendering, script, clusterRtl, hasVariation, out string cluster, out bool partial,
                out bool verifyPresentation, ranges.Window(start, original.Length), start, rejected);
            bool textOnly = verifyPresentation && original.Contains('\ufe0e');
            inherited = script;
            if (!hasVariation && script == "hang" && cluster.Length > 1 && UnicodeTextData.Grapheme(cluster[0]) == GraphemeClass.LV &&
                UnicodeTextData.Grapheme(cluster[1]) == GraphemeClass.T)
            {
                string jamo = UnicodeTextData.Canonical(cluster, compose: false);
                if (Covers(faces[face], jamo)) cluster = jamo;
            }
            int ordinal = 0, precedingScalar = -1;
            bool normalized = !ReferenceEquals(original, cluster);
            foreach (Rune rune in cluster.EnumerateRunes())
            {
                int previousScalar = precedingScalar;
                precedingScalar = rune.Value;
                // Normalized runes share the resolved level for their source grapheme.
                int level = bidi == null ? baseLevel : normalized ? clusterLevel : bidi.Levels[firstScalar + ordinal];
                ordinal++;
                if (Font.IsBidiControl(rune.Value)) continue;
                if (bidi == null && UnicodeTextData.Direction(rune.Value) is BidiClass.BN or BidiClass.LRE or BidiClass.RLE
                    or BidiClass.LRO or BidiClass.RLO or BidiClass.PDF) level = -1;
                if (level < 0)
                {
                    if (!ShapesBoundaryNeutral(rune.Value, script)) continue;
                    level = segments.Count > 0 ? segments[^1].Level : baseLevel;
                }
                if (IsFontVariationSelector(rune.Value) &&
                    segments.Count > 0 && segments[^1].Face == face && segments[^1].Glyphs[^1].Start == start)
                {
                    var previous = segments[^1].Glyphs[^1];
                    int variant = previous.Scalar == previousScalar && !IsFontVariationSelector(previousScalar)
                        ? faces[face].FindVariationGlyph(previousScalar, rune.Value) : 0;
                    if (variant != 0) { previous.Id = variant; continue; }
                    if (faces[face].FindGlyph(rune.Value) == 0) continue;
                }
                int mapped = (level & 1) == 0 ? rune.Value : UnicodeTextData.Mirror(rune.Value);
                int id = faces[face].FindGlyph(mapped);
                bool unicodeMirrored = mapped != rune.Value && id != 0;
                if (mapped != rune.Value && id == 0) id = faces[face].FindGlyph(rune.Value);
                // An inserted circle belongs to the constraint, so keep the face's
                // missing glyph if that face cannot draw the circle.
                bool syntheticCircle = constrainedVowel && rune.Value == 0x25cc && (ordinal > 1 || scalar != 0x25cc);
                if (id == 0 && !syntheticCircle && !UnicodeTextData.DefaultIgnorable(rune.Value))
                {
                    // Prefer whole-cluster shaping. If only the base is covered, attach a
                    // nonspacing mark from another face to the base's final visual cell.
                    if (partial && ordinal > 1 && UnicodeTextData.Category(rune.Value) == 2)
                    {
                        int markFace = FindFace(rune.ToString(), false, true, script, clusterRtl, out _, out _);
                        if (markFace >= 0)
                        {
                            var source = faces[markFace];
                            int metric = data.GetMetricIndex(source, source.FindGlyph(rune.Value), Pixels * GetSourceScale(markFace));
                            (fallbackMarks ??= []).Add((start, metric));
                            continue;
                        }
                    }
                    id = faces[face].FindGlyph(Rune.ReplacementChar.Value);
                    if (id == 0) id = faces[face].FindGlyph('?');
                }
                if (segments.Count == 0 || segments[^1].Level != level || segments[^1].Face != face || segments[^1].Script != script)
                    segments.Add(new(level, face, script, []));
                var segment = segments[^1];
                segment.Glyphs.Add(new(id, rune.Value, start, end) { UnicodeMirrored = unicodeMirrored, HasVariationSelector = hasVariation });
                if (verifyPresentation)
                {
                    var requests = segment.Requests ??= [];
                    if (requests.Count == 0 || requests[^1].Start != start) requests.Add(new(start, textOnly));
                }
            }
        }

        return segments;
    }

    private float ShapeLine(string line, int offset, float y, List<StbGlyphPosition> output, List<TextCell> cells,
        out int pendingContextStart, bool? rightToLeft = null, float advanceReduction = 0, TextFeatureSlice ranges = default)
    {
        pendingContextStart = int.MaxValue;
        if (line.Contains('\t'))
        {
            float x = 0;
            var runs = new BidiText(line, rightToLeft).Line(0, line.Length);
            for (int i = 0; i < runs.Length; i++)
            {
                var run = runs[i];
                if (i > 0) x += Spacing;
                if (line[run.Start] == '\t')
                {
                    float end = x + Font.TabAdvance(x, TabInterval - 4 * advanceReduction);
                    cells.Add(new(offset + run.Start, offset + run.End, x, end, run.RightToLeft == true));
                    x = end;
                    continue;
                }
                int firstGlyph = output.Count, firstCell = cells.Count;
                float width = ShapeLine(line[run.Start..run.End], offset + run.Start, y, output, cells,
                    out int runPending, run.RightToLeft, advanceReduction, ranges);
                if (run.End == line.Length) pendingContextStart = runPending;
                for (int g = firstGlyph; g < output.Count; g++) output[g] = output[g] with { X = output[g].X + x };
                for (int c = firstCell; c < cells.Count; c++) cells[c] = cells[c] with { Left = cells[c].Left + x, Right = cells[c].Right + x };
                x += width;
            }
            return x;
        }
        var segments = ShapeSegments(line, offset, false, rightToLeft, ranges, out var fallbackMarks, out pendingContextStart);
        return PositionLine(line, offset, y, output, cells, segments, fallbackMarks, advanceReduction, ranges, ref pendingContextStart);
    }

    private List<Segment> ShapeSegments(string line, int offset, bool vertical, bool? rightToLeft, TextFeatureSlice ranges,
        out List<(int Start, int Metric)> fallbackMarks, out int pendingContextStart)
    {
        bool hasTextSelector = line.Contains('\ufe0e');
        HashSet<(int Start, int Face)> rejected = null;
        while (true)
        {
            var segments = BuildSegments(line, offset, vertical, rightToLeft, ranges, rejected, out fallbackMarks);
            bool retry = false;
            int candidatePending = int.MaxValue;
            foreach (var segment in segments)
            {
                var face = faces[segment.Face];
                bool? horizontalRtl = vertical ? null : (segment.Level & 1) != 0;
                string script = ResolveScript(face, segment.Script, horizontalRtl);
                segment.Reordered = ShapeGlyphs(segment.Glyphs, face, script, horizontalRtl, ranges);
                if (ReferenceEquals(segment, segments[^1]))
                    foreach (var glyph in segment.Glyphs) candidatePending = Math.Min(candidatePending, glyph.PendingContextStart);
                bool afterJoiner = false;
                segment.Glyphs.RemoveAll(glyph =>
                {
                    if (IsHiddenIgnorable(face, glyph))
                    {
                        afterJoiner |= glyph.Scalar == 0x200d;
                        return true;
                    }
                    if (afterJoiner)
                    {
                        glyph.FollowsHiddenJoiner = true;
                        afterJoiner = false;
                    }
                    return false;
                });
                if (segment.Requests is not { } requests) continue;
                float pixels = Pixels * GetSourceScale(segment.Face);
                foreach (var glyph in segment.Glyphs)
                {
                    int index = requests.BinarySearch(new(glyph.Start, false));
                    if (index < 0) index = ~index;
                    for (; index < requests.Count && requests[index].Start < glyph.End; index++)
                    {
                        var request = requests[index];
                        bool matches = request.TextOnly ? face.HasTextGlyph(glyph.Id, pixels / StbFontData.Resolution, vertical) :
                            !(hasTextSelector && line.AsSpan(glyph.Start - offset, glyph.End - glyph.Start).Contains('\ufe0e')) &&
                            face.HasColor(glyph.Id, pixels, vertical, pixels / StbFontData.Resolution);
                        if (!matches) retry |= (rejected ??= []).Add((request.Start, segment.Face));
                    }
                }
            }
            // Retry the failed preferences together. Their new faces can split or join
            // segments, so the remaining tentative preferences need revalidation.
            if (!retry)
            {
                pendingContextStart = candidatePending;
                return segments;
            }
        }
    }

    private float PositionLine(string line, int offset, float y, List<StbGlyphPosition> output, List<TextCell> cells,
        List<Segment> segments, List<(int Start, int Metric)> fallbackMarks, float advanceReduction, TextFeatureSlice ranges,
        ref int pendingContextStart)
    {
        int lineCellStart = cells.Count;
        bool hasTextSelector = line.Contains('\ufe0e');
        int[] order = Enumerable.Range(0, segments.Count).ToArray();
        BidiParagraph.Reorder(order, segments.Select(s => s.Level).ToArray());
        float pen = 0;
        bool hasPrevious = false;
        foreach (int index in order)
        {
            var segment = segments[index];
            var face = faces[segment.Face];
            var glyphs = segment.Glyphs;
            var tables = face.Tables;
            bool rtl = (segment.Level & 1) != 0;
            string script = ResolveScript(face, segment.Script, rtl);
            var reordered = segment.Reordered;
            if (glyphs.Count == 0) continue;
            var classes = GlyphClasses(tables);
            float pixels = Pixels * GetSourceScale(segment.Face);
            bool kerned = ApplyGlyphPositioning(segment, script, pixels, line, offset, hasTextSelector, ranges, vertical: false,
                offsetUseMark: !rtl, classes);
            if (index == segments.Count - 1)
                foreach (var glyph in glyphs) pendingContextStart = Math.Min(pendingContextStart, glyph.PendingContextStart);
            bool legacyKerning = !kerned && !tables["kern"].Empty && (Features?.Value("kern") != false || ranges.Includes("kern"));
            float scale = pixels / (tables["head"].U16(18) * StbFontData.Resolution);
            if (rtl) glyphs.Reverse();
            if (hasPrevious) pen += Spacing;
            hasPrevious = true;
            var origins = new Dictionary<ShapedGlyph, float>(glyphs.Count);
            var ligatures = new Dictionary<(int, int), ShapedGlyph>();
            var extents = new Dictionary<(int Start, int End), (float Left, float Right)>();
            ShapedGlyph previous = null;
            int previousCell = -1;
            foreach (var glyph in glyphs)
            {
                if (legacyKerning && previous != null && (ranges.Empty ||
                    ranges.Value("kern", previous.Start, Features?.Number("kern") ?? 1) > 0 && ranges.Value("kern", glyph.Start, Features?.Number("kern") ?? 1) > 0))
                    pen += face.GetLegacyKerning(previous.Id, glyph.Id) * scale;
                // A pre-base vowel can cross an editing boundary. All glyphs in that
                // reordered syllable share a visual extent while keeping their source
                // offsets for feature ranges and positioning.
                var key = reordered?.GetValueOrDefault(glyph.Syllable, (glyph.Start, glyph.End)) ?? (glyph.Start, glyph.End);
                if (previous != null && previousCell != key.Start) pen += Spacing;
                previousCell = key.Start;
                origins[glyph] = pen;
                float right = pen + glyph.Advance * scale;
                if (classes.Class(glyph.Id) == 2 || !ligatures.ContainsKey(key)) ligatures[key] = glyph;
                // A negative adjustment inside a cell can move its final caret
                // back from the farthest intermediate glyph origin.
                extents[key] = extents.TryGetValue(key, out var extent)
                    ? (extent.Left, Math.Max(extent.Left, right)) : (pen, Math.Max(pen, right));
                pen = right;
                previous = glyph;
            }
            int segmentCellStart = cells.Count;
            bool hasLigatureCells = false;
            foreach (var (range, extent) in extents)
            {
                string source = line[(range.Start - offset)..(range.End - offset)];
                int[] starts = UnicodeBreaks.Starts(source);
                hasLigatureCells |= starts.Length > 1;
                var ligature = ligatures[range];
                var carets = new ClusterCaretRanges(source, starts, source.Length);
                float[] stops = carets.VisibleCount > 1 ? face.CaretStops(ligature.Id, carets.VisibleCount - 1, origins[ligature] + ligature.X * scale,
                    scale, pixels / StbFontData.Resolution, extent.Left, extent.Right) : null;
                carets.Append(cells, range.Start, extent.Left, extent.Right, rtl, stops);
            }
            if (hasLigatureCells && extents.Count > 1) MergeLigatureCells(cells, segmentCellStart);
            var shifts = advanceReduction == 0 ? null : AdjustAdvances(cells, segmentCellStart, advanceReduction, ref pen);
            foreach (var glyph in glyphs)
            {
                var root = glyph;
                float x = root.X, dy = root.Y;
                while (root.AttachedTo != null)
                {
                    root = root.AttachedTo;
                    x += root.X;
                }
                float gx = origins[root] + x * scale, gy = y - dy * scale;
                // Attached marks follow their base; an RTL ligature starts at its visual left edge.
                if (shifts != null) gx += shifts[rtl ? root.End - 1 : root.Start];
                AppendPositionedGlyph(output, face, glyph, pixels, gx, gy, PresentationFor(glyph, line, offset, hasTextSelector),
                    vertical: false, attachmentSource: root == glyph ? -1 : root.Start);
            }
        }
        if (fallbackMarks != null)
        {
            var cellsByStart = new Dictionary<int, TextCell>();
            for (int i = lineCellStart; i < cells.Count; i++)
                cellsByStart[cells[i].Start] = cells[i];
            foreach (var (start, index) in fallbackMarks)
            {
                if (!cellsByStart.TryGetValue(start, out var cell)) continue;
                float center = (cell.Left + cell.Right) / 2;
                var metric = data.GetMetrics(index);
                float inkCenter = (metric.X + metric.Width / 2f) / StbFontData.Resolution;
                output.Add(new(index, center - inkCenter, y, Source: start, SourceEnd: cell.End));
            }
        }
        if (line.Contains('\u00ad'))
        {
            var logical = cells.Skip(lineCellStart).OrderBy(c => c.Start).ToArray();
            int n = 0;
            for (int i = line.IndexOf('\u00ad'); i >= 0; i = line.IndexOf('\u00ad', i + 1))
            {
                int at = offset + i;
                while (n < logical.Length && logical[n].Start < at) n++;
                if (n < logical.Length && logical[n].Start == at) continue;
                var neighbor = n > 0 ? logical[n - 1] : logical.FirstOrDefault();
                float x = (n > 0) != neighbor.RightToLeft ? neighbor.Right : neighbor.Left;
                cells.Add(new(at, at + 1, x, x, neighbor.RightToLeft));
            }
        }
        return pen;
    }

    private readonly ref struct ClusterCaretRanges
    {
        private readonly ReadOnlySpan<int> starts;
        private readonly int end;
        private readonly bool[] hidden;
        internal int VisibleCount { get; }
        internal int VisibleLength { get; }

        internal ClusterCaretRanges(ReadOnlySpan<char> text, ReadOnlySpan<int> starts, int end)
        {
            this.starts = starts;
            this.end = end;
            int visible = starts.Length, length = end - starts[0];
            if (starts.Length > 1)
                for (int i = 0; i < starts.Length; i++)
                {
                    int limit = EndAt(i);
                    if (!IsIgnorableGrapheme(text[starts[i]..limit])) continue;
                    (hidden ??= new bool[starts.Length])[i] = true;
                    visible--;
                    length -= limit - starts[i];
                }
            // Keep the full span when shaping explicitly painted an all-ignorable group.
            if (visible == 0) hidden = null;
            VisibleCount = visible == 0 ? starts.Length : visible;
            VisibleLength = visible == 0 ? end - starts[0] : length;
        }

        private int EndAt(int i) => i + 1 < starts.Length ? starts[i + 1] : end;

        internal void Append(List<TextCell> cells, int offset, float left, float right, bool rtl, float[] stops)
        {
            int count = VisibleCount;
            float step = (right - left) / count;
            int before = 0;
            for (int i = 0; i < starts.Length; i++)
            {
                int after = hidden?[i] == true ? before : before + 1;
                int first = rtl ? count - after : before, last = rtl ? count - before : after;
                cells.Add(new(offset + starts[i], offset + EndAt(i), Position(first), Position(last), rtl));
                before = after;
            }

            float Position(int index) => stops?[index] ?? (index == count ? right : left + index * step);
        }
    }

    private static bool IsIgnorableGrapheme(ReadOnlySpan<char> text)
    {
        foreach (var rune in text.EnumerateRunes())
            if (!UnicodeTextData.DefaultIgnorable(rune.Value)) return false;
        return true;
    }

    private static FontTable GlyphClasses(OpenTypeTables tables)
    {
        var gdef = tables["GDEF"];
        return gdef.Empty ? default : gdef.Offset(4);
    }

    private bool ApplyGlyphPositioning(Segment segment, string script, float pixels, string line, int offset,
        bool hasTextSelector, TextFeatureSlice ranges, bool vertical, bool offsetUseMark, FontTable classes)
    {
        var face = faces[segment.Face];
        var tables = face.Tables;
        offsetUseMark &= script[3] == '3' && tables["GPOS"].Empty;
        bool keepMarkAdvance = script is "dev2" or "bng2" or "gur2" or "gjr2" or "ory2" or "tml2" or "tel2" or "knd2" or "mlm2" or "khmr";
        foreach (var glyph in segment.Glyphs)
        {
            glyph.Advance = tables.Advance(glyph.Id);
            if (vertical ? face.HasVerticalBitmapStrikeMetrics : face.HasBitmapStrikeMetrics)
            {
                var presentation = PresentationFor(glyph, line, offset, hasTextSelector);
                if (presentation != GlyphPresentation.Default || tables["COLR"].Empty || !tables.ColorLayers(glyph.Id).Any())
                {
                    int metricIndex = data.GetMetricIndex(face, glyph.Id, pixels, presentation, verticalBitmap: vertical);
                    var metrics = data.GetMetrics(metricIndex);
                    if (metrics.Bitmap.VerticalPlacement)
                    {
                        glyph.BitmapVerticalAdvance = metrics.Advance / StbFontData.Resolution;
                        glyph.BitmapVerticalOrigin = metrics.BitmapVerticalOrigin;
                    }
                    else if (metrics.Bitmap.StrikeAdvance.HasValue)
                    {
                        glyph.Advance = metrics.Advance / metrics.Scale;
                    }
                }
            }
            if (keepMarkAdvance || classes.Class(glyph.Id) != 3 || glyph.Scalar is 0x302e or 0x302f) continue;
            if (offsetUseMark) glyph.X -= glyph.Advance;
            glyph.Advance = 0;
        }
        var positioning = new OpenTypeShaper(tables, segment.Script, Language, true, segment.Glyphs, Features,
            pixels / StbFontData.Resolution, ranges, vertical);
        bool kerned = positioning.ApplyPositioning(vertical ? face.VerticalOrigin : null, rightToLeft: (segment.Level & 1) != 0);
        if (script == "hang") PositionHangulTones(segment.Glyphs, face, vertical);
        return kerned;
    }

    private static GlyphPresentation PresentationFor(ShapedGlyph glyph, string line, int offset, bool hasTextSelector) =>
        hasTextSelector && line.AsSpan(glyph.Start - offset, glyph.End - glyph.Start).Contains('\ufe0e')
        ? GlyphPresentation.Text : GlyphPresentation.Default;

    private void AppendPositionedGlyph(List<StbGlyphPosition> output, StbFontFace face, ShapedGlyph glyph, float pixels,
        float x, float y, GlyphPresentation presentation, bool vertical, int attachmentSource = -1)
    {
        int before = output.Count;
        var tables = face.Tables;
        bool color = presentation == GlyphPresentation.Default;
        if (color && !tables["COLR"].Empty && !face.HasSvgGlyph(glyph.Id) && ColorGlyphPaint.Root(tables["COLR"], glyph.Id).Empty)
            foreach (var layer in tables.ColorLayers(glyph.Id))
                output.Add(new(data.GetMetricIndex(face, layer.Glyph, pixels, GlyphPresentation.Outline), x, y, layer.Color,
                    Source: glyph.Start, SourceEnd: glyph.End, BaseGlyphId: glyph.Id, AttachmentSource: attachmentSource));
        if (before != output.Count) return;
        int metricIndex = data.GetMetricIndex(face, glyph.Id, pixels, presentation, verticalBitmap: vertical);
        output.Add(new(metricIndex, x, y, Source: glyph.Start, SourceEnd: glyph.End, AttachmentSource: attachmentSource));
        if (color && face.Bitmaps?.DrawOutlines == true && data.GetMetrics(metricIndex).Bitmap.RelativeToOutline && face.HasOutline(glyph.Id))
            output.Add(new(data.GetMetricIndex(face, glyph.Id, pixels, GlyphPresentation.Outline), x, y,
                Source: glyph.Start, SourceEnd: glyph.End, AttachmentSource: attachmentSource));
    }

    private static void MergeLigatureCells(List<TextCell> cells, int start)
    {
        // A grapheme can share a ligature and still have its own advancing glyphs.
        // Keep the visual span from both cells and let the advancing cell absorb a zero-width mark.
        var indices = new Dictionary<int, int>();
        int write = start;
        for (int i = start; i < cells.Count; i++)
        {
            var cell = cells[i];
            if (indices.TryAdd(cell.Start, write)) cells[write++] = cell;
            else
            {
                int index = indices[cell.Start];
                var existing = cells[index];
                if (cell.Right <= cell.Left) continue;
                cells[index] = existing.Right <= existing.Left ? cell : existing with
                {
                    Left = Math.Min(existing.Left, cell.Left),
                    Right = Math.Max(existing.Right, cell.Right)
                };
            }
        }
        cells.RemoveRange(write, cells.Count - write);
    }

    private static Dictionary<int, float> AdjustAdvances(List<TextCell> cells, int start, float reduction, ref float pen)
    {
        var visual = cells.Skip(start).OrderBy(c => c.Left).ThenBy(c => c.Right).ToArray();
        cells.RemoveRange(start, cells.Count - start);
        var shifts = new Dictionary<int, float>(visual.Length);
        float shift = 0;
        for (int i = 0; i < visual.Length; i++)
        {
            var cell = visual[i];
            shifts[cell.Start] = shifts[cell.End - 1] = shift;
            float left = cell.Left + shift;
            float next = i + 1 < visual.Length ? visual[i + 1].Left : pen;
            float available = Math.Max(0, Math.Min(cell.Right, next) - cell.Left);
            shift -= Math.Min(available, reduction * (cell.End - cell.Start));
            cells.Add(cell with { Left = left, Right = cell.Right + shift });
        }
        pen += shift;
        return shifts;
    }

    private static readonly string[] CommonFeatures = ["rlig", "rclt", "calt", "liga", "clig"];
    private static bool ShapesBoundaryNeutral(int scalar, string script) =>
        scalar is 0x180e or 0x200c or 0x200d or >= 0xe0020 and <= 0xe007f || scalar == 0x2060 && script is "gjr2" or "mlm2";
    private static bool HasFontVariationSelector(string text)
    {
        foreach (var rune in text.EnumerateRunes())
            if (IsFontVariationSelector(rune.Value)) return true;
        return false;
    }

    private static bool IsMongolianSelector(int scalar) => scalar is >= 0x180b and <= 0x180d or 0x180f;
    private static bool IsFontVariationSelector(int scalar) =>
        IsMongolianSelector(scalar) || scalar is >= 0xfe00 and <= 0xfe0f or >= 0xe0100 and <= 0xe01ef;

    // Emoji presentation and Mongolian joining keep their existing shaping
    // and fallback rules. Other selectors can request a specific cmap form.
    private static bool IsExplicitFontVariantSelector(int scalar) => scalar is >= 0xfe00 and <= 0xfe0d or >= 0xe0100 and <= 0xe01ef;

    private static bool HasExplicitFontVariant(string text)
    {
        int previous = -1;
        foreach (var rune in text.EnumerateRunes())
        {
            if (previous >= 0 && IsExplicitFontVariantSelector(rune.Value) && !UnicodeTextData.DefaultIgnorable(previous)) return true;
            previous = rune.Value;
        }
        return false;
    }
    private static readonly string[] IndicFeatures = ["nukt", "akhn", "rphf", "rkrf", "pref", "blwf", "half", "abvf", "pstf", "vatu", "cjct"];
    private static readonly string[] IndicForms = ["pres", "abvs", "blws", "psts", "haln"];
    private static bool UsesJoiningForms(string script) => script is "adlm" or "arab" or "chrs" or "rohg" or "mand"
        or "mani" or "mong" or "nko " or "ougr" or "phag" or "phlp" or "sogd" or "syrc";

    private static void StartSubstitution(OpenTypeShaper shaper, string script, bool? horizontalRtl, bool deferLocalization = false)
    {
        if (shaper.RequiredFeature is { } tag)
        {
            // Known features keep their script-specific stage and masks. An unlisted required
            // feature must still produce input for the subsequent optional substitutions.
            bool scheduled = tag is "rvrn" or "locl" or "ccmp" or "vert" or "vrt2" || CommonFeatures.Contains(tag) || script switch
            {
                _ when UsesJoiningForms(script) => tag is "isol" or "init" or "medi" or "fina" ||
                    script == "syrc" && tag is "fin2" or "fin3" or "med2",
                "hang" => tag is "ljmo" or "vjmo" or "tjmo",
                "dev2" or "bng2" or "tml2" => IndicFeatures.Contains(tag) || IndicForms.Contains(tag),
                "gur2" or "gur3" or "ory2" or "ory3" => IndicFeatures.Contains(tag) || IndicPresentation.Contains(tag),
                "knd2" or "knd3" => IndicFeatures.Contains(tag) || IndicForms.Contains(tag),
                "tel2" or "tel3" => IndicFeatures.Contains(tag) || IndicForms.Contains(tag) ||
                    script == "tel3" && UseJoining.Contains(tag),
                "bali" or "java" or "sund" or "tibt" or "gran" or "cakm" or "lana" => tag is "rphf" or "pref" || UseInitial.Contains(tag) || UseBasic.Contains(tag) || UseJoining.Contains(tag) || IndicForms.Contains(tag),
                "mym2" => MyanmarFeatures.Contains(tag) || IndicForms.Contains(tag),
                "khmr" => KhmerBasic.Contains(tag) || KhmerPresentation.Contains(tag),
                "sinh" => tag is "rphf" or "pref" || SinhalaInitial.Contains(tag) || SinhalaBasic.Contains(tag) || SinhalaJoining.Contains(tag) || IndicForms.Contains(tag),
                "gjr2" or "gjr3" or "mlm2" or "mlm3" => IndicSyllableBasic.Contains(tag) || IndicForms.Contains(tag),
                _ => false
            };
            if (!scheduled) shaper.Apply(tag);
        }
        shaper.Apply("rvrn");
        if (horizontalRtl == false) { shaper.Apply("ltra"); shaper.Apply("ltrm"); }
        if (horizontalRtl == true) { shaper.Apply("rtla"); shaper.Apply("rtlm", static glyph => !glyph.UnicodeMirrored); }
        if (deferLocalization || script is "khmr" or "sinh" or "tel2" or "tel3") return;
        shaper.Apply("locl");
        shaper.Apply("ccmp");
    }

    private void ApplySubstitution(List<ShapedGlyph> glyphs, OpenTypeTables tables, string script, string language, bool? horizontalRtl = null, TextFeatureSlice ranges = default)
    {
        var gsub = new OpenTypeShaper(tables, script, language, false, glyphs, Features, ranges: ranges);
        StartSubstitution(gsub, script, horizontalRtl);
        if (script == "hang") { gsub.Apply("ljmo"); gsub.Apply("vjmo"); gsub.Apply("tjmo"); }
        if (UsesJoiningForms(script))
        {
            int previous = -1;
            for (int i = 0; i < glyphs.Count; i++)
            {
                var joining = UnicodeTextData.Joining(glyphs[i].Scalar);
                if (joining == JoiningType.T) continue;
                if (joining == JoiningType.U) { previous = -1; continue; }
                bool connects = previous >= 0 && (joining is JoiningType.D or JoiningType.R or JoiningType.C) &&
                    (UnicodeTextData.Joining(glyphs[previous].Scalar) is JoiningType.D or JoiningType.L or JoiningType.C);
                glyphs[i].ShapingForm = connects ? "fina" : "isol";
                if (connects) glyphs[previous].ShapingForm = glyphs[previous].ShapingForm == "fina" ? "medi" : "init";
                else if (script == "syrc" && previous >= 0 && joining is JoiningType.R or JoiningType.D or JoiningType.C)
                {
                    var prior = glyphs[previous];
                    if (glyphs[i].Scalar == 0x0710)
                        glyphs[i].ShapingForm = prior.Scalar is 0x0715 or 0x0716 or 0x072a or 0x072f ? "fin3" : "fin2";
                    if (prior.Scalar == 0x0710)
                        prior.ShapingForm = prior.ShapingForm == "fina" ? "med2" : "isol";
                }
                previous = i;
            }
            if (script == "mong")
                for (int i = 1; i < glyphs.Count; i++)
                    if (IsMongolianSelector(glyphs[i].Scalar)) glyphs[i].ShapingForm = glyphs[i - 1].ShapingForm;
            if (script is "arab" or "syrc" or "mong")
            {
                gsub.Apply("isol"); gsub.Apply("fina");
                if (script == "syrc") { gsub.Apply("fin2"); gsub.Apply("fin3"); }
                gsub.Apply("medi");
                if (script == "syrc") gsub.Apply("med2");
                gsub.Apply("init");
            }
            else gsub.ApplyJoiningStage();
        }
        if (script == "dev2")
        {
            foreach (string feature in IndicFeatures) gsub.Apply(feature);
            // Reorder the pre-base vowel within its syllable after half/conjunct substitution.
            for (int i = 1; i < glyphs.Count; i++)
            {
                if (glyphs[i].Scalar != 0x093f) continue;
                int start = i;
                while (start > 0 && glyphs[start - 1].Start == glyphs[i].Start) start--;
                if (start < i) { var vowel = glyphs[i]; glyphs.RemoveAt(i); glyphs.Insert(start, vowel); }
            }
            foreach (string feature in IndicForms) gsub.Apply(feature);
        }
        if (script is "mong" or "syrc") gsub.ApplyJoiningLigatures();
        else
        {
            foreach (string feature in CommonFeatures)
            {
                if (script == "hang" && feature == "calt" && Features?.Value("calt") == null)
                    gsub.Apply(feature, glyph => ranges.Value(feature, glyph.Start, 0) != 0 ||
                        UnicodeTextData.Grapheme(glyph.Scalar) is not (GraphemeClass.L or GraphemeClass.V or GraphemeClass.T));
                else gsub.Apply(feature);
            }
        }
        gsub.ApplyRequested();
    }
}
