using System.Text;
using WindEngine.Fonts;
using WindEngine.Text.Shaping.OpenType;
using WindEngine.Text.Shaping.Scripts;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Shaping;

internal sealed class ClusterSelector(ShapingRun context)
{
    internal int FaceFor(string original, string script, bool? horizontalRtl, bool preserveVariation, out string cluster, out bool partial,
        out bool verifyPresentation, TextFeatureSlice ranges, int start, HashSet<(int Start, int Face)> rejected)
    {
        // A cmap variation mapping is keyed by the actual input scalar and
        // selector. Canonical composition can silently replace that key.
        string canonical = preserveVariation ? original : UnicodeTextData.Canonical(original);
        bool textOnly = canonical.Contains('\ufe0e');
        bool color = !textOnly && PrefersColor(canonical);
        if (preserveVariation && VariationSelectors.HasExplicitFontVariant(canonical))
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
        UnicodeScalar.DecodeRune(cluster, out int units);
        return Math.Max(0, FindFace(cluster[..units], color, textOnly, script, horizontalRtl, out _, out _, ranges: ranges));
    }

    private static bool PrefersColor(ReadOnlySpan<char> cluster)
    {
        foreach (Rune rune in cluster.EnumerateRunes())
            if (rune.Value is 0xfe0f or 0x20e3 || UnicodeTextData.EmojiPresentation(rune.Value)) return true;
        return false;
    }

    internal int FindFace(string cluster, bool preferColor, bool textOnly, string script, bool? horizontalRtl,
        out string rendering, out bool verifyPresentation, string original = null, TextFeatureSlice ranges = default,
        int start = -1, HashSet<(int Start, int Face)> rejected = null, bool hasSelectors = false, bool requireVariant = false)
    {
        string decomposed = null;
        bool Match(FontFace face, out string value)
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
            for (int f = 0; f < context.PrimaryCount; f++)
            {
                var face = context.Faces[f];
                bool color = face.Bitmaps?.HasColor == true || face.Svg != null || !face.Tables["COLR"].Empty;
                if (pass == 0 && !color) continue;
                if (!Match(face, out rendering)) continue;
                if (!color || pass == 1 && !textOnly) return f;
                if (start < 0)
                {
                    if (HasPresentation(face, rendering, context.Pixels * context.GetSourceScale(f), textOnly, script, horizontalRtl, ranges)) return f;
                }
                else if (rejected?.Contains((start, f)) != true)
                {
                    verifyPresentation = true;
                    return f;
                }
            }
            if (context.Fallbacks == null) continue;
            for (int slot = 0; slot < FontFallbackChain.Count; slot++)
            {
                if ((slot == FontFallbackChain.ColorSlot) != (pass == 0)) continue;
                // Selectors can use surrogate pairs without needing a supplementary glyph.
                if (slot == FontFallbackChain.UpperSlot && !HasSupplementaryGlyph(cluster) &&
                    !HasSupplementaryGlyph(original) && !HasSupplementaryGlyph(decomposed)) continue;
                int index = context.PrimaryCount + slot;
                var probe = context.Faces[index] ?? (requireVariant ? context.Fallbacks.Measurement?.Get(slot) : null);
                if (probe == null) probe = context.Faces[index] = context.Fallbacks.Get(slot);
                if (!Match(probe, out rendering)) continue;
                var face = context.Faces[index] ??= context.Fallbacks.Get(slot);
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

    internal static bool Covers(FontFace face, ReadOnlySpan<char> cluster, bool hasSelectors = false, bool requireVariant = false)
    {
        var runes = cluster.EnumerateRunes();
        while (runes.MoveNext())
        {
            int scalar = runes.Current.Value;
            if (UnicodeTextData.DefaultIgnorable(scalar)) continue;
            if (hasSelectors)
            {
                var next = runes;
                if (next.MoveNext() && VariationSelectors.IsFontVariationSelector(next.Current.Value))
                {
                    int selector = next.Current.Value;
                    if (face.FindVariationGlyph(scalar, selector) != 0)
                    {
                        runes = next;
                        continue;
                    }
                    if (requireVariant && VariationSelectors.IsExplicitFontVariantSelector(selector)) return false;
                }
            }
            if (face.FindGlyph(scalar) == 0) return false;
        }
        return true;
    }

    private bool HasPresentation(FontFace face, string cluster, float pixels, bool textOnly, string script, bool? horizontalRtl, TextFeatureSlice ranges)
    {
        var glyphs = new List<ShapedGlyph>();
        bool hasVariation = VariationSelectors.HasFontVariationSelector(cluster);
        int precedingScalar = -1;
        foreach (var rune in cluster.EnumerateRunes())
        {
            int previousScalar = precedingScalar;
            precedingScalar = rune.Value;
            if (glyphs.Count > 0 && VariationSelectors.IsFontVariationSelector(rune.Value))
            {
                var last = glyphs[^1];
                int variant = last.Scalar == previousScalar && !VariationSelectors.IsFontVariationSelector(previousScalar)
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
        if (glyphs.Count > 0) ScriptShaper.ShapeGlyphs(context.Options, glyphs, face, ScriptShaper.ResolveScript(face, script, horizontalRtl), horizontalRtl, ranges);
        float ppem = pixels / FontCache.Resolution;
        bool vertical = !horizontalRtl.HasValue;
        return glyphs.Where(g => !ScriptShaper.IsHiddenIgnorable(face, g))
            .All(g => textOnly ? face.HasTextGlyph(g.Id, ppem, vertical) : face.HasColor(g.Id, pixels, vertical, ppem));
    }
}
