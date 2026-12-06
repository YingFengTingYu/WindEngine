using System;
using System.Collections.Generic;

namespace WindEngine
{
    internal readonly record struct StbGlyphPosition(int GlyphIndex, float X, float Y, Color? PaletteColor = null,
        bool Clockwise = false, int Source = 0, int SourceEnd = 0, int BaseGlyphId = -1, int AttachmentSource = -1);
    internal readonly record struct StbTextLayout(StbGlyphPosition[] Glyphs, int Count, float Width, TextCell[] Cells, int PendingContextStart);
    // 相同字体源、字号和字距共用排版；颜色、偏移、粗细不改变排版缓存。
    internal sealed partial class StbFontRun
    {
        private readonly StbFontData data;
        private readonly StbFontFace[] faces;
        private readonly float[] sourceScales;
        private readonly bool legacy;
        private bool invalidated;
        private readonly Dictionary<(string, int, bool?, float), StbTextLayout> layouts = new(32);
        internal string Language { get; }
        internal FontFeatureSettings Features { get; }
        internal FontFallbackChain Fallbacks { get; }
        private StbFontRun measurementRun;
        // Probes and retained glyphs have separate caches. Only retained glyphs need paint data.
        internal StbFontRun ForMeasurement(bool vertical = false) => Fallbacks?.Measurement is { } metrics && (!vertical || Fallbacks.HasVerticalMeasurement)
            ? measurementRun ??= data.GetRun(faces.AsSpan(0, primaryCount), Pixels, Spacing, legacy, sourceScales, Language, metrics, Features)
            : this;
        private readonly int primaryCount;
        public float Pixels { get; }
        public float Spacing { get; }
        public float TabInterval { get; }
        public float Ascent { get; }
        public float LineHeight { get; }
        private float ColumnWidth { get; }
        public int LogicalAscent { get; }
        public int LogicalHeight { get; }
        public int LayoutCount => this.layouts.Count;
        internal bool IsValid => !this.invalidated && !this.data.IsDisposed;

        internal bool UsesAny(HashSet<StbFontFace> sources)
        {
            foreach (StbFontFace face in this.faces)
            {
                if (sources.Contains(face))
                {
                    return true;
                }
            }

            return false;
        }

        internal void Invalidate()
        {
            this.invalidated = true;
            this.layouts.Clear();
            this.verticalLayouts.Clear();
        }

        public StbFontRun(StbFontData data, StbFontFace[] faces, float pixels, float spacing, bool legacy, float[] sourceScales, string language, FontFallbackChain fallbacks, FontFeatureSettings features)
        {
            Features = features;
            Language = language;
            this.data = data;
            primaryCount = faces.Length;
            Fallbacks = fallbacks;
            this.faces = fallbacks == null ? faces : new StbFontFace[primaryCount + FontFallbackChain.Count];
            if (fallbacks != null) faces.CopyTo(this.faces, 0);
            this.sourceScales = sourceScales;
            this.legacy = legacy;
            Pixels = pixels;
            Spacing = spacing;
            float primaryPixels = pixels * GetSourceScale(0);
            var tables = faces[0].Tables;
            float em = primaryPixels / StbFontData.Resolution;
            int space = faces[0].FindGlyph(' ');
            float spaceAdvance = space == 0 ? em / 2 : tables.Advance(space) * em / tables["head"].U16(18);
            if (space != 0 && faces[0].HasBitmapStrikeMetrics)
            {
                int metricIndex = data.GetMetricIndex(faces[0], space, primaryPixels);
                var metrics = data.GetMetrics(metricIndex);
                if (metrics.Bitmap.StrikeAdvance.HasValue) spaceAdvance = metrics.Advance / StbFontData.Resolution;
            }
            TabInterval = 4 * spaceAdvance;
            var lineMetrics = faces[0].HasMonochromeStrikes ? faces[0].GetBitmapLineMetrics(em) : default;
            if (lineMetrics.Height > 0)
            {
                float scale = em / lineMetrics.Ppem;
                Ascent = MathF.Round(lineMetrics.Ascent * scale * StbFontData.Resolution) / StbFontData.Resolution;
                LineHeight = MathF.Round(lineMetrics.Height * scale * StbFontData.Resolution) / StbFontData.Resolution;
                LogicalAscent = (int)MathF.Round(lineMetrics.Ascent * scale);
                LogicalHeight = (int)MathF.Round(lineMetrics.Height * scale);
            }
            else
            {
                Ascent = faces[0].GetAscent(primaryPixels) / StbFontData.Resolution;
                LineHeight = faces[0].GetHeight(primaryPixels) / StbFontData.Resolution;
                LogicalAscent = faces[0].GetAscent(em);
                LogicalHeight = faces[0].GetHeight(em);
            }
            ColumnWidth = lineMetrics.ColumnWidth > 0 ? lineMetrics.ColumnWidth * em / lineMetrics.Ppem : LineHeight;
        }

        private float GetSourceScale(int index) => index >= this.sourceScales.Length ? 1f : this.sourceScales[index];
        public bool Matches(ReadOnlySpan<StbFontFace> otherFaces, float pixels, float spacing, bool isLegacy, ReadOnlySpan<float> otherScales)
        {
            if (!IsValid || Pixels != pixels || Spacing != spacing || this.legacy != isLegacy || primaryCount != otherFaces.Length)
            {
                return false;
            }

            for (int i = 0; i < primaryCount; i++)
            {
                if (this.faces[i] != otherFaces[i] || GetSourceScale(i) != (otherScales.IsEmpty ? 1f : otherScales[i]))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
