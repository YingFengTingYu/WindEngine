using System;
using System.Collections.Generic;
using System.Text;

namespace WindEngine
{
    internal readonly record struct StbGlyphPosition(int GlyphIndex, float X, float Y);
    internal readonly record struct StbTextLayout(StbGlyphPosition[] Glyphs, int Count, float Width);
    // 临时文本视图：不把 Rune 或 StringBuilder 转换成新的 string。
    internal ref struct StbTextSource
    {
        private readonly ReadOnlySpan<char> text;
        private readonly StringBuilder builder;
        private int index;
        public StbTextSource(ReadOnlySpan<char> text)
        {
            this.text = text;
            this.builder = null;
            this.index = 0;
        }

        public StbTextSource(StringBuilder builder)
        {
            this.text = default;
            this.builder = builder;
            this.index = 0;
        }

        public int Length => this.builder?.Length ?? this.text.Length;

        public bool Read(out Rune rune)
        {
            while (this.index < Length)
            {
                if (this.builder == null)
                {
                    rune = Font.DecodeRune(this.text[this.index..], out int consumed);
                    this.index += consumed;
                }
                else
                {
                    char first = this.builder[this.index++];
                    if (char.IsHighSurrogate(first) && this.index < this.builder.Length && Rune.TryCreate(first, this.builder[this.index], out rune))
                    {
                        this.index++;
                    }
                    else
                    {
                        rune = char.IsSurrogate(first) ? Rune.ReplacementChar : new Rune(first);
                    }
                }

                if (rune.IsBmp && TextLineBreaker.IsHardBreak((char)rune.Value))
                {
                    if (rune.Value == '\r' && index < Length && (builder == null ? text[index] : builder[index]) == '\n') index++;
                    rune = new Rune('\n');
                }
                if (!Font.IsIgnoredModifier(rune))
                {
                    return true;
                }
            }

            rune = default;
            return false;
        }
    }

    // 相同字体源、字号和字距共用排版；颜色、偏移、粗细不改变排版缓存。
    internal sealed class StbFontRun
    {
        private readonly StbFontData data;
        private readonly StbFontFace[] faces;
        private readonly float[] sourceScales;
        private readonly bool legacy;
        private bool invalidated;
        private readonly Dictionary<int, int> codepoints = new(128);
        private readonly Dictionary<(string, int), StbTextLayout> layouts = new(32);
        public float Pixels { get; }
        public float Spacing { get; }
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
        }

        public StbFontRun(StbFontData data, StbFontFace[] faces, float pixels, float spacing, bool legacy, float[] sourceScales)
        {
            this.data = data;
            this.faces = faces;
            this.sourceScales = sourceScales;
            this.legacy = legacy;
            Pixels = pixels;
            Spacing = spacing;
            float primaryPixels = pixels * GetSourceScale(0);
            Ascent = faces[0].GetAscent(primaryPixels) / StbFontData.Resolution;
            LineHeight = faces[0].GetHeight(primaryPixels) / StbFontData.Resolution;
            LogicalAscent = faces[0].GetAscent(primaryPixels / StbFontData.Resolution);
            LogicalHeight = faces[0].GetHeight(primaryPixels / StbFontData.Resolution);
        }

        private float GetSourceScale(int index) => this.sourceScales.Length == 0 ? 1f : this.sourceScales[index];
        public bool Matches(ReadOnlySpan<StbFontFace> otherFaces, float pixels, float spacing, bool isLegacy, ReadOnlySpan<float> otherScales)
        {
            if (!IsValid || Pixels != pixels || Spacing != spacing || this.legacy != isLegacy || this.faces.Length != otherFaces.Length)
            {
                return false;
            }

            for (int i = 0; i < this.faces.Length; i++)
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

                StbFontFace face = this.faces[0];
                float sourceScale = GetSourceScale(0);
                int glyph = 0;
                for (int i = 0; i < this.faces.Length; i++)
                {
                    StbFontFace candidate = this.faces[i];
                    glyph = candidate.FindGlyph(rune.Value);
                    if (glyph != 0)
                    {
                        face = candidate;
                        sourceScale = GetSourceScale(i);
                        break;
                    }
                }

                if (glyph == 0)
                {
                    for (int i = 0; i < this.faces.Length; i++)
                    {
                        StbFontFace candidate = this.faces[i];
                        glyph = candidate.FindGlyph(Rune.ReplacementChar.Value);
                        if (glyph != 0)
                        {
                            face = candidate;
                            sourceScale = GetSourceScale(i);
                            break;
                        }
                    }

                    if (glyph == 0)
                    {
                        glyph = face.FindGlyph('?');
                    }
                }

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

        public float MeasureWidth(StbTextSource text)
        {
            float x = 0f;
            float width = 0f;
            int previous = -1;
            while (text.Read(out Rune rune))
            {
                if (rune.Value == '\r')
                {
                    continue;
                }

                if (rune.Value == '\n')
                {
                    x = 0f;
                    previous = -1;
                    continue;
                }

                int glyph = GetGlyph(rune);
                x += GetSpacing(previous, glyph) + this.data.GetMetrics(glyph).Advance / StbFontData.Resolution;
                width = Math.Max(width, x);
                previous = glyph;
            }

            return width;
        }

        public float MeasureWidth(string text, int lineSpacing)
        {
            lock (this.data.SyncRoot)
            {
                ObjectDisposedException.ThrowIf(!IsValid, this);
                if (this.layouts.TryGetValue((text, lineSpacing), out StbTextLayout cached))
                {
                    return cached.Width;
                }

                float width = MeasureWidth(new StbTextSource(text.AsSpan()));
                if (text.Length <= 4096)
                {
                    if (this.layouts.Count >= 512)
                    {
                        this.layouts.Clear();
                    }

                    // 仅测量时不分配字形位置数组；真正绘制时补全同一个缓存项。
                    this.layouts[(text, lineSpacing)] = new StbTextLayout(null, 0, width);
                }

                return width;
            }
        }

        public float MeasureHeight(StbTextSource text, string spaceChar)
        {
            float height = 0f;
            float spaceHeight = -1f;
            while (text.Read(out Rune rune))
            {
                if (Rune.IsWhiteSpace(rune))
                {
                    if (spaceHeight < 0f)
                    {
                        spaceHeight = 0f;
                        StbTextSource replacement = new(spaceChar.AsSpan());
                        while (replacement.Read(out Rune spaceRune))
                        {
                            if (spaceRune.Value is not ('\r' or '\n'))
                            {
                                spaceHeight = Math.Max(spaceHeight, GlyphHeight(spaceRune));
                            }
                        }
                    }

                    height = Math.Max(height, spaceHeight);
                }
                else
                {
                    height = Math.Max(height, GlyphHeight(rune));
                }
            }

            return height;
        }

        private int GlyphHeight(Rune rune)
        {
            StbGlyphMetrics glyph = this.data.GetMetrics(GetGlyph(rune));
            return (int)(Ascent + Math.Max(0, glyph.Y + glyph.Height) / StbFontData.Resolution);
        }

        public bool TryGetLayout(string text, int lineSpacing, out StbTextLayout layout)
        {
            lock (this.data.SyncRoot)
            {
                ObjectDisposedException.ThrowIf(!IsValid, this);
                return this.layouts.TryGetValue((text, lineSpacing), out layout) && layout.Glyphs != null;
            }
        }

        public StbTextLayout GetLayout(string text, int lineSpacing)
        {
            lock (this.data.SyncRoot)
            {
                if (TryGetLayout(text, lineSpacing, out StbTextLayout cached))
                {
                    return cached;
                }

                // 直接写连续结构体数组，不逐字 new，也不再 List.ToArray 二次搬运。
                StbGlyphPosition[] positions = new StbGlyphPosition[text.Length];
                float width = BuildLayout(new StbTextSource(text.AsSpan()), lineSpacing, positions, out int count);
                StbTextLayout layout = new(positions, count, width);
                if (this.layouts.Count >= 512)
                {
                    this.layouts.Clear();
                }

                this.layouts[(text, lineSpacing)] = layout;
                return layout;
            }
        }

        public float BuildLayout(StbTextSource text, int lineSpacing, Span<StbGlyphPosition> positions, out int count)
        {
            count = 0;
            float x = 0f;
            float y = 0f;
            float width = 0f;
            int previous = -1;
            while (text.Read(out Rune rune))
            {
                if (rune.Value == '\r')
                {
                    continue;
                }

                if (rune.Value == '\n')
                {
                    x = 0f;
                    y += LineHeight + lineSpacing;
                    previous = -1;
                    continue;
                }

                int glyph = GetGlyph(rune);
                x += GetSpacing(previous, glyph);
                positions[count++] = new StbGlyphPosition(glyph, x, y);
                x += this.data.GetMetrics(glyph).Advance / StbFontData.Resolution;
                width = Math.Max(width, x);
                previous = glyph;
            }

            return width;
        }
    }
}
