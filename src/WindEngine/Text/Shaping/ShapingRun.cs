using WindEngine.Text.HitTesting;
using WindEngine.Graphics.Drawing;
using System;
using System.Collections.Generic;
using WindEngine.Fonts;
using WindEngine.Fonts.Rasterization;
using WindEngine.Text.Vertical;

namespace WindEngine.Text.Shaping
{
    internal readonly record struct GlyphPosition(GlyphEntry Entry, float X, float Y, Color? PaletteColor = null,
        bool Clockwise = false, int Source = 0, int SourceEnd = 0, int BaseGlyphId = -1, int AttachmentSource = -1);
    internal readonly record struct ShapedLine(GlyphPosition[] Glyphs, int Count, float Width, TextCell[] Cells, int PendingContextStart);
    // 相同字体源、字号和字距共用排版；颜色、偏移、粗细不改变排版缓存。
    internal sealed class ShapingRun
    {
        private readonly FontCache data;
        private readonly FontFace[] faces;
        private readonly float[] sourceScales;
        private readonly bool legacy;
        internal FontCache Cache => data;
        internal FontFace[] Faces => faces;
        internal int PrimaryCount => primaryCount;
        internal ScriptOptions Options => new(Features, Language);
        internal SegmentShaper Segments { get; }
        internal GlyphPositioner Positioner { get; }
        private readonly HorizontalShaper horizontal;
        internal VerticalComposer Columns { get; }

        internal ShapedLine Shape(string text, int lineSpacing, bool cache, bool? rightToLeft = null,
            float advanceReduction = 0, TextFeatureSlice ranges = default) =>
            horizontal.Shape(text, lineSpacing, cache, rightToLeft, advanceReduction, ranges);
        internal string Language { get; }
        internal FontFeatureSettings Features { get; }
        internal FontFallbackChain Fallbacks { get; }
        private ShapingRun measurementRun;
        // Probes and retained glyphs have separate caches. Only retained glyphs need paint data.
        internal ShapingRun ForMeasurement(bool vertical = false) => Fallbacks?.Measurement is { } metrics && (!vertical || Fallbacks.HasVerticalMeasurement)
            ? measurementRun ??= data.GetRun(faces.AsSpan(0, primaryCount), Pixels, Spacing, legacy, sourceScales, Language, metrics, Features)
            : this;
        private readonly int primaryCount;
        public float Pixels { get; }
        public float Spacing { get; }
        public float TabInterval { get; }
        public float Ascent { get; }
        public float LineHeight { get; }
        internal float ColumnWidth { get; }
        public int LogicalAscent { get; }
        public int LogicalHeight { get; }
        // Even a run evicted from the lookup list can still be held by a live font.
        internal bool IsValid
        {
            get
            {
                if (data.IsDisposed) return false;
                foreach (var face in faces)
                    if (face?.IsDisposed == true) return false;
                return true;
            }
        }

        internal bool UsesAny(HashSet<FontFace> sources)
        {
            foreach (FontFace face in this.faces)
            {
                if (sources.Contains(face))
                {
                    return true;
                }
            }

            return false;
        }

        public ShapingRun(FontCache data, FontFace[] faces, float pixels, float spacing, bool legacy, float[] sourceScales, string language, FontFallbackChain fallbacks, FontFeatureSettings features)
        {
            Segments = new(this);
            Positioner = new(this);
            horizontal = new(this);
            Columns = new(this);
            Features = features;
            Language = language;
            this.data = data;
            primaryCount = faces.Length;
            Fallbacks = fallbacks;
            this.faces = fallbacks == null ? faces : new FontFace[primaryCount + FontFallbackChain.Count];
            if (fallbacks != null) faces.CopyTo(this.faces, 0);
            this.sourceScales = sourceScales;
            this.legacy = legacy;
            Pixels = pixels;
            Spacing = spacing;
            float primaryPixels = pixels * GetSourceScale(0);
            var tables = faces[0].Tables;
            float em = primaryPixels / FontCache.Resolution;
            int space = faces[0].FindGlyph(' ');
            float spaceAdvance = space == 0 ? em / 2 : tables.Advance(space) * em / tables["head"].U16(18);
            if (space != 0 && faces[0].HasBitmapStrikeMetrics)
            {
                var metricIndex = data.Metrics.Get(faces[0], space, primaryPixels);
                var metrics = metricIndex.Metrics;
                if (metrics.Bitmap.StrikeAdvance.HasValue) spaceAdvance = metrics.Advance / FontCache.Resolution;
            }
            TabInterval = 4 * spaceAdvance;
            var lineMetrics = faces[0].HasMonochromeStrikes ? faces[0].GetBitmapLineMetrics(em) : default;
            if (lineMetrics.Height > 0)
            {
                float scale = em / lineMetrics.Ppem;
                Ascent = MathF.Round(lineMetrics.Ascent * scale * FontCache.Resolution) / FontCache.Resolution;
                LineHeight = MathF.Round(lineMetrics.Height * scale * FontCache.Resolution) / FontCache.Resolution;
                LogicalAscent = (int)MathF.Round(lineMetrics.Ascent * scale);
                LogicalHeight = (int)MathF.Round(lineMetrics.Height * scale);
            }
            else
            {
                Ascent = faces[0].GetAscent(primaryPixels) / FontCache.Resolution;
                LineHeight = faces[0].GetHeight(primaryPixels) / FontCache.Resolution;
                LogicalAscent = faces[0].GetAscent(em);
                LogicalHeight = faces[0].GetHeight(em);
            }
            ColumnWidth = lineMetrics.ColumnWidth > 0 ? lineMetrics.ColumnWidth * em / lineMetrics.Ppem : LineHeight;
        }

        internal float GetSourceScale(int index) => index >= this.sourceScales.Length ? 1f : this.sourceScales[index];
        public bool Matches(ReadOnlySpan<FontFace> otherFaces, float pixels, float spacing, bool isLegacy, ReadOnlySpan<float> otherScales)
        {
            if (!IsValid || Pixels != pixels || Spacing != spacing || this.legacy != isLegacy || primaryCount != otherFaces.Length)
            {
                return false;
            }

            for (int i = 0; i < primaryCount; i++)
            {
                if (this.faces[i] != BclCompat.ReadAt(otherFaces,i) || GetSourceScale(i) != (otherScales.IsEmpty ? 1f : BclCompat.ReadAt(otherScales,i)))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
