using System;
using System.Collections.Generic;
using System.Text;

namespace WindEngine
{
    internal readonly record struct StbGlyphPosition(int GlyphIndex, float X, float Y, Color? PaletteColor = null, bool Clockwise = false, int Source = 0);
    internal readonly record struct StbTextLayout(StbGlyphPosition[] Glyphs, int Count, float Width, TextCell[] Cells);
    // 相同字体源、字号和字距共用排版；颜色、偏移、粗细不改变排版缓存。
    internal sealed partial class StbFontRun
    {
        private readonly StbFontData data;
        private readonly StbFontFace[] faces;
        private readonly float[] sourceScales;
        private readonly bool legacy;
        private bool invalidated;
        private readonly Dictionary<int, int> codepoints = new(128);
        private readonly Dictionary<(string, int, bool?, float), StbTextLayout> layouts = new(32);
        internal string Language { get; }
        internal FontFeatureSettings Features { get; }
        internal FontFallbackChain Fallbacks { get; }
        private readonly int primaryCount;
        public float Pixels { get; }
        public float Spacing { get; }
        public float TabInterval { get; }
        public float Ascent { get; }
        public float LineHeight { get; }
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
            this.codepoints.Clear();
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
            TabInterval = 4 * (space == 0 ? em / 2 : tables.Advance(space) * em / tables["head"].U16(18));
            Ascent = faces[0].GetAscent(primaryPixels) / StbFontData.Resolution;
            LineHeight = faces[0].GetHeight(primaryPixels) / StbFontData.Resolution;
            LogicalAscent = faces[0].GetAscent(primaryPixels / StbFontData.Resolution);
            LogicalHeight = faces[0].GetHeight(primaryPixels / StbFontData.Resolution);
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

        public int GetGlyph(Rune rune)
        {
            lock (this.data.SyncRoot)
            {
                ObjectDisposedException.ThrowIf(!IsValid, this);
                if (this.codepoints.TryGetValue(rune.Value, out int index))
                {
                    return index;
                }

                Span<char> text = stackalloc char[2];
                int count = rune.EncodeToUtf16(text);
                int selected = FindFace(text[..count], rune.Value, UnicodeTextData.EmojiPresentation(rune.Value), false);
                var face = faces[Math.Max(0, selected)];
                float sourceScale = GetSourceScale(Math.Max(0, selected));
                int glyph = face.FindGlyph(rune.Value);
                if (glyph == 0) glyph = face.FindGlyph(Rune.ReplacementChar.Value);
                if (glyph == 0) glyph = face.FindGlyph('?');
                index = this.data.GetMetricIndex(face, glyph, Pixels * sourceScale);
                if (this.codepoints.Count >= 16384)
                {
                    this.codepoints.Clear();
                }

                this.codepoints.Add(rune.Value, index);
                return index;
            }
        }

        public float GetSpacing(int previous, int current)
        {
            lock (this.data.SyncRoot)
            {
                ObjectDisposedException.ThrowIf(!IsValid, this);
                if (previous < 0)
                {
                    return 0f;
                }

                StbGlyphMetrics left = this.data.GetMetrics(previous);
                StbGlyphMetrics right = this.data.GetMetrics(current);
                return Spacing + (left.Face == right.Face && left.Scale == right.Scale ? right.Face.GetKerning(left.GlyphId, right.GlyphId, right.Scale) / StbFontData.Resolution : 0f);
            }
        }

    }
}
