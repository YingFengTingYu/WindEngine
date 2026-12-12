using System.Text;
using WindEngine.Fonts;
using WindEngine.Fonts.Rasterization;
using WindEngine.Text.Bidi;
using WindEngine.Text.Shaping.Scripts;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Shaping;

internal sealed class SegmentShaper(ShapingRun context)
{
    private readonly ClusterSelector selector = new(context);

    private List<Segment> BuildSegments(string line, int offset, bool vertical, bool? rightToLeft, TextFeatureSlice ranges,
        HashSet<(int Start, int Face)> rejected, out List<(int Start, GlyphEntry Metric)> fallbackMarks)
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
            if (scalar == 0x00ad || UnicodeScalar.IsBidiControl(scalar)) continue;
            if (scalarIndex == firstScalar + 1 && UnicodeTextData.Direction(scalar) == BidiClass.BN && !VariationSelectors.ShapesBoundaryNeutral(scalar, inherited)) continue;
            int start = offset + element.Start, end = start + original.Length;
            bool constrainedVowel = !ReferenceEquals(rendering, original);
            string script = UnicodeTextData.OpenTypeScript(scalar);
            if (script == null || script == "tml2" && scalar is >= 0x0be6 and <= 0x0bf2)
                script = IndicSyllables.IndicPlaceholderScript(scalar, scalars.AsSpan(firstScalar, scalarIndex - firstScalar), inherited) ?? script;
            script ??= inherited ?? scalars.Select(UnicodeTextData.OpenTypeScript).FirstOrDefault(s => s != null) ?? "DFLT";
            int clusterLevel = bidi?.Levels[firstScalar] ?? baseLevel;
            if (clusterLevel < 0) clusterLevel = segments.Count > 0 ? segments[^1].Level : baseLevel;
            bool? clusterRtl = vertical ? null : (clusterLevel & 1) != 0;
            bool hasVariation = VariationSelectors.HasFontVariationSelector(original);
            int face = selector.FaceFor(rendering, script, clusterRtl, hasVariation, out string cluster, out bool partial,
                out bool verifyPresentation, ranges.Window(start, original.Length), start, rejected);
            bool textOnly = verifyPresentation && original.Contains('\ufe0e');
            inherited = script;
            if (!hasVariation && script == "hang" && cluster.Length > 1 && UnicodeTextData.Grapheme(cluster[0]) == GraphemeClass.LV &&
                UnicodeTextData.Grapheme(cluster[1]) == GraphemeClass.T)
            {
                string jamo = UnicodeTextData.Canonical(cluster, compose: false);
                if (ClusterSelector.Covers(context.Faces[face], jamo)) cluster = jamo;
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
                if (UnicodeScalar.IsBidiControl(rune.Value)) continue;
                if (bidi == null && UnicodeTextData.Direction(rune.Value) is BidiClass.BN or BidiClass.LRE or BidiClass.RLE
                    or BidiClass.LRO or BidiClass.RLO or BidiClass.PDF) level = -1;
                if (level < 0)
                {
                    if (!VariationSelectors.ShapesBoundaryNeutral(rune.Value, script)) continue;
                    level = segments.Count > 0 ? segments[^1].Level : baseLevel;
                }
                if (VariationSelectors.IsFontVariationSelector(rune.Value) &&
                    segments.Count > 0 && segments[^1].Face == face && segments[^1].Glyphs[^1].Start == start)
                {
                    var previous = segments[^1].Glyphs[^1];
                    int variant = previous.Scalar == previousScalar && !VariationSelectors.IsFontVariationSelector(previousScalar)
                        ? context.Faces[face].FindVariationGlyph(previousScalar, rune.Value) : 0;
                    if (variant != 0) { previous.Id = variant; continue; }
                    if (context.Faces[face].FindGlyph(rune.Value) == 0) continue;
                }
                int mapped = (level & 1) == 0 ? rune.Value : UnicodeTextData.Mirror(rune.Value);
                int id = context.Faces[face].FindGlyph(mapped);
                bool unicodeMirrored = mapped != rune.Value && id != 0;
                if (mapped != rune.Value && id == 0) id = context.Faces[face].FindGlyph(rune.Value);
                // An inserted circle belongs to the constraint, so keep the face's
                // missing glyph if that face cannot draw the circle.
                bool syntheticCircle = constrainedVowel && rune.Value == 0x25cc && (ordinal > 1 || scalar != 0x25cc);
                if (id == 0 && !syntheticCircle && !UnicodeTextData.DefaultIgnorable(rune.Value))
                {
                    // Prefer whole-cluster shaping. If only the base is covered, attach a
                    // nonspacing mark from another face to the base's final visual cell.
                    if (partial && ordinal > 1 && UnicodeTextData.Category(rune.Value) == 2)
                    {
                        int markFace = selector.FindFace(rune.ToString(), false, true, script, clusterRtl, out _, out _);
                        if (markFace >= 0)
                        {
                            var source = context.Faces[markFace];
                            var metric = context.Cache.Metrics.Get(source, source.FindGlyph(rune.Value), context.Pixels * context.GetSourceScale(markFace));
                            (fallbackMarks ??= []).Add((start, metric));
                            continue;
                        }
                    }
                    id = context.Faces[face].FindGlyph(Rune.ReplacementChar.Value);
                    if (id == 0) id = context.Faces[face].FindGlyph('?');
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

    internal List<Segment> ShapeSegments(string line, int offset, bool vertical, bool? rightToLeft, TextFeatureSlice ranges,
        out List<(int Start, GlyphEntry Metric)> fallbackMarks, out int pendingContextStart)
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
                var face = context.Faces[segment.Face];
                bool? horizontalRtl = vertical ? null : (segment.Level & 1) != 0;
                string script = ScriptShaper.ResolveScript(face, segment.Script, horizontalRtl);
                segment.Reordered = ScriptShaper.ShapeGlyphs(context.Options, segment.Glyphs, face, script, horizontalRtl, ranges);
                if (ReferenceEquals(segment, segments[^1]))
                    foreach (var glyph in segment.Glyphs) candidatePending = Math.Min(candidatePending, glyph.PendingContextStart);
                bool afterJoiner = false;
                segment.Glyphs.RemoveAll(glyph =>
                {
                    if (ScriptShaper.IsHiddenIgnorable(face, glyph))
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
                float pixels = context.Pixels * context.GetSourceScale(segment.Face);
                foreach (var glyph in segment.Glyphs)
                {
                    int index = requests.BinarySearch(new(glyph.Start, false));
                    if (index < 0) index = ~index;
                    for (; index < requests.Count && requests[index].Start < glyph.End; index++)
                    {
                        var request = requests[index];
                        bool matches = request.TextOnly ? face.HasTextGlyph(glyph.Id, pixels / FontCache.Resolution, vertical) :
                            !(hasTextSelector && line.AsSpan(glyph.Start - offset, glyph.End - glyph.Start).Contains('\ufe0e')) &&
                            face.HasColor(glyph.Id, pixels, vertical, pixels / FontCache.Resolution);
                        if (!matches) retry |= (rejected ??= []).Add((request.Start, segment.Face));
                    }
                }
            }
            // Retry the failed preferences together. Their new context.Faces can split or join
            // segments, so the remaining tentative preferences need revalidation.
            if (!retry)
            {
                pendingContextStart = candidatePending;
                return segments;
            }
        }
    }
}
