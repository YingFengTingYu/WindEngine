using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text;
using System.Runtime.CompilerServices;

namespace WindEngine
{
    public sealed class TrueTypeFont : Font
    {
        private readonly StbFontData data;
        private readonly bool ownsData;
        private readonly FontLayer[] layers;
        private readonly StbFontSource[][] primarySources;
        internal Action OnDisposed { get; set; }

        private readonly bool[] enabledLayers;
        private readonly int layoutLayer;
        private readonly bool legacy;
        private readonly int legacyStroke;
        private readonly Dictionary<(string, int, float, float), CachedStringInfo> wrapped = new();
        private bool disposed;
        public float ScaleX = 1f;
        public float ScaleY = 1f;
        public int CharacterOffsetMagic;
        public string SpaceChar = "k";
        public bool StringWidthCachingEnabled = true;
        internal TrueTypeFont(float size, int stroke, FontStyleDefinition definition, Func<string, ReadOnlyMemory<byte>> readFont, StbFontData sharedData = null) : this(size, stroke, definition, sharedData, sharedData == null, readFont, null)
        {
        }

        internal TrueTypeFont(float size, int stroke, FontStyleDefinition definition, StbFontData sharedData, Func<string, StbFontFace> readFace, StbFontFace[] defaultFaces = null, Func<string, StbFontSource[]> readSourceChain = null) : this(size, stroke, definition, sharedData, false, null, readFace, defaultFaces, readSourceChain)
        {
        }

        private TrueTypeFont(float size, int stroke, FontStyleDefinition definition, StbFontData fontData, bool ownsData, Func<string, ReadOnlyMemory<byte>> readFont, Func<string, StbFontFace> readFace, StbFontFace[] defaultFaces = null, Func<string, StbFontSource[]> readSourceChain = null)
        {
            this.legacy = definition == null;
            this.legacyStroke = Math.Max(stroke, 0);
            ResolvedFontLayer[] definitions = (definition ?? new FontStyleDefinition()).Resolve(size);
            this.ownsData = ownsData;
            this.data = fontData ?? throw new ArgumentNullException(nameof(fontData));
            this.layers = new FontLayer[definitions.Length];
            this.primarySources = new StbFontSource[definitions.Length][];
            this.enabledLayers = new bool[definitions.Length];
            this.layoutLayer = definitions.Length - 1;
            Dictionary<string, StbFontSource[]> loadedSources = new(StringComparer.Ordinal);
            // 兼容旧 font/fallback ID，每个被引用资源最多展开 16 个文件。
            StbFontFace[] faceBuffer = ArrayPool<StbFontFace>.Shared.Rent(9 * 16 + (defaultFaces?.Length ?? 0));
            Span<float> sourceScales = stackalloc float[faceBuffer.Length];
            try
            {
                for (int i = 0; i < definitions.Length; i++)
                {
                    ResolvedFontLayer style = definitions[i];
                    int sourceCount = style.Sources?.Length ?? style.Fallback.Length + 1;
                    int faceCount = 0;
                    for (int j = 0; j < sourceCount; j++)
                    {
                        FontSourceDefinition source = style.Sources?[j];
                        string id = source?.Resource ?? (j == 0 ? style.Font : style.Fallback[j - 1]);
                        string key = id ?? string.Empty;
                        if (!loadedSources.TryGetValue(key, out StbFontSource[] chain))
                        {
                            if (source == null && readSourceChain != null)
                            {
                                chain = readSourceChain(id);
                            }
                            else
                            {
                                StbFontFace face = readFace != null ? readFace(id) : this.data.LoadFace(readFont(id).Span);
                                chain = face == null ? [] : [new StbFontSource(face, 1f)];
                            }

                            loadedSources.Add(key, chain);
                        }

                        foreach (StbFontSource entry in chain)
                        {
                            faceBuffer[faceCount] = entry.Face;
                            if (source?.NormalizeHeight == true && (entry.Face.EmHeight <= 0f || faceBuffer[0].EmHeight <= 0f))
                            {
                                throw new System.IO.InvalidDataException("normalize_height requires positive font vertical metrics: " + id);
                            }

                            sourceScales[faceCount++] = entry.Scale * (source?.Scale ?? 1f) * (source?.NormalizeHeight == true ? faceBuffer[0].EmHeight / entry.Face.EmHeight : 1f);
                        }
                    }

                    this.primarySources[i] = new StbFontSource[faceCount];
                    for (int sourceIndex = 0; sourceIndex < faceCount; sourceIndex++)
                    {
                        this.primarySources[i][sourceIndex] = new StbFontSource(faceBuffer[sourceIndex], sourceScales[sourceIndex]);
                    }

                    if (defaultFaces != null)
                    {
                        foreach (StbFontFace fallback in defaultFaces)
                        {
                            bool duplicate = false;
                            for (int j = 0; j < faceCount; j++)
                            {
                                duplicate |= faceBuffer[j] == fallback;
                            }

                            if (!duplicate)
                            {
                                sourceScales[faceCount] = 1f;
                                faceBuffer[faceCount++] = fallback;
                            }
                        }
                    }

                    if (faceCount == 0)
                    {
                        throw new System.IO.InvalidDataException("No available font source for layer: " + style.Name);
                    }

                    StbFontRun run = this.data.GetRun(faceBuffer.AsSpan(0, faceCount), style.Size * 4f / 3f * StbFontData.Resolution, style.Spacing, this.legacy, sourceScales[..faceCount]);
                    this.layers[i] = new FontLayer(style, run);
                    this.enabledLayers[i] = style.Enabled;
                    if (definition?.LayoutLayer == style.Name)
                    {
                        this.layoutLayer = i;
                    }
                }

                StbFontRun layout = this.layers[this.layoutLayer].Run;
                this.Ascent = layout.LogicalAscent;
                this.Height = layout.LogicalHeight;
                this.LineSpacingOffset = definition?.LineSpacingOffset ?? 0;
                this.data.SourcesInvalidated += OnSourcesInvalidated;
            }
            catch
            {
                if (ownsData)
                {
                    this.data.Dispose();
                }

                throw;
            }
            finally
            {
                ArrayPool<StbFontFace>.Shared.Return(faceBuffer, clearArray: true);
            }
        }

        public override void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            this.data.SourcesInvalidated -= OnSourcesInvalidated;
            this.wrapped.Clear();
            DisposalBatch cleanup = new();
            if (this.ownsData)
            {
                cleanup.Dispose(this.data);
            }

            Action release = OnDisposed;
            OnDisposed = null;
            if (release != null)
            {
                cleanup.Run(release);
            }

            cleanup.ThrowIfFailed();
        }

        internal void ClearLayoutCache() => this.wrapped.Clear();
        internal void ReplaceFallbackFaces(StbFontFace[] faces)
        {
            if (this.disposed)
            {
                return;
            }

            for (int index = 0; index < this.layers.Length; index++)
            {
                ResolvedFontLayer style = this.layers[index].Style;
                List<StbFontSource> sources = new(this.primarySources[index]);
                foreach (StbFontFace face in faces)
                {
                    if (!sources.Any(source => ReferenceEquals(source.Face, face)))
                    {
                        sources.Add(new StbFontSource(face, 1f));
                    }
                }

                StbFontRun run = this.data.GetRun(sources.Select(source => source.Face).ToArray(), style.Size * 4f / 3f * StbFontData.Resolution, style.Spacing, this.legacy, sources.Select(source => source.Scale).ToArray());
                this.layers[index] = new FontLayer(style, run);
            }

            Ascent = this.layers[this.layoutLayer].Run.LogicalAscent;
            Height = this.layers[this.layoutLayer].Run.LogicalHeight;
            ClearLayoutCache();
        }

        public Vector2 GetScale()
        {
            return new Vector2(this.ScaleX, this.ScaleY);
        }

        public int GetLayerCount()
        {
            return this.layers.Length;
        }

        public string GetLayerName(int layer)
        {
            return this.layers[layer].Style.Name;
        }

        public bool IsLayerEnabled(int layer)
        {
            return this.enabledLayers[layer];
        }

        public void EnableLayer(int layer, bool enabled)
        {
            this.enabledLayers[layer] = enabled;
        }

        public float MeasureTextWidth(string text)
        {
            EnsureActive();
            if (string.IsNullOrEmpty(text))
            {
                return 0f;
            }

            StbFontRun run = this.layers[this.layoutLayer].Run;
            float width = this.StringWidthCachingEnabled ? run.MeasureWidth(text, this.LineSpacingOffset) : run.MeasureWidth(new StbTextSource(text.AsSpan()));
            return Math.Max(0f, width * this.ScaleX - GetCharacterOffset(new StbTextSource(text.AsSpan())));
        }

        public float MeasureTextWidth(ReadOnlySpan<char> text)
        {
            EnsureActive();
            return Math.Max(0f, this.layers[this.layoutLayer].Run.MeasureWidth(new StbTextSource(text)) * this.ScaleX - GetCharacterOffset(new StbTextSource(text)));
        }

        public override int StringWidth(string text)
        {
            return (int)Math.Ceiling(MeasureTextWidth(text));
        }

        public int StringWidth(StringBuilder text)
        {
            EnsureActive();
            float width = this.layers[this.layoutLayer].Run.MeasureWidth(new StbTextSource(text)) * this.ScaleX - GetCharacterOffset(new StbTextSource(text));
            return (int)Math.Ceiling(Math.Max(0f, width));
        }

        private float GetCharacterOffset(StbTextSource source)
        {
            if (this.CharacterOffsetMagic == 0)
            {
                return 0f;
            }

            int length = 0;
            while (source.Read(out Rune rune))
            {
                length += rune.Utf16SequenceLength;
            }

            return this.CharacterOffsetMagic * length;
        }

        public Vector2 MeasureString(string text)
        {
            return new Vector2(StringWidth(text), StringHeight(text));
        }

        public int StringHeight(string text)
        {
            EnsureActive();
            return (int)(this.layers[this.layoutLayer].Run.MeasureHeight(new StbTextSource(text.AsSpan()), this.SpaceChar) * this.ScaleY);
        }

        public override int CharWidth(char character)
        {
            return char.IsSurrogate(character) ? 0 : RuneWidth(new Rune(character));
        }

        public override int RuneWidth(Rune rune)
        {
            return (int)Math.Ceiling(RuneAdvanceUnkerned(rune));
        }

        public override int CharWidthKern(char current, char previous)
        {
            return char.IsSurrogate(current) ? 0 : RuneWidthKern(new Rune(current), previous);
        }

        public override int RuneWidthKern(Rune current, char previous)
        {
            return (int)Math.Ceiling(RuneAdvance(current, previous == '\0' || char.IsSurrogate(previous) ? null : new Rune(previous)));
        }

        public override float RuneAdvance(Rune current, Rune? previous)
        {
            EnsureActive();
            if (current.Value is '\r' or '\n' || IsIgnoredModifier(current))
            {
                return 0f;
            }

            StbFontRun run = this.layers[this.layoutLayer].Run;
            int currentIndex = run.GetGlyph(current);
            int previousIndex = previous.HasValue && previous.Value.Value is not ('\r' or '\n') && !IsIgnoredModifier(previous.Value) ? run.GetGlyph(previous.Value) : -1;
            return (this.data.GetMetrics(currentIndex).Advance / StbFontData.Resolution + run.GetSpacing(previousIndex, currentIndex)) * this.ScaleX - this.CharacterOffsetMagic * current.Utf16SequenceLength;
        }

        internal bool IsValid
        {
            get
            {
                if (this.disposed || this.data.IsDisposed)
                {
                    return false;
                }

                foreach (FontLayer layer in this.layers)
                {
                    if (!layer.Run.IsValid)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        private void OnSourcesInvalidated()
        {
            if (!IsValid)
            {
                Dispose();
            }
        }

        private void EnsureActive()
        {
            ObjectDisposedException.ThrowIf(!IsValid, this);
        }

        private float RuneAdvanceUnkerned(Rune rune)
        {
            EnsureActive();
            if (rune.Value is '\r' or '\n' || IsIgnoredModifier(rune))
            {
                return 0f;
            }

            int index = this.layers[this.layoutLayer].Run.GetGlyph(rune);
            return Math.Max(0f, this.data.GetMetrics(index).Advance / StbFontData.Resolution * this.ScaleX - this.CharacterOffsetMagic * rune.Utf16SequenceLength);
        }

        private StbTextLayout GetLayout(StbFontRun run, StbTextSource source, string text, ref StbGlyphPosition[] scratch)
        {
            if (text != null && this.StringWidthCachingEnabled && source.Length <= 4096)
            {
                return run.GetLayout(text, this.LineSpacingOffset);
            }

            scratch ??= ArrayPool<StbGlyphPosition>.Shared.Rent(source.Length);
            float width = run.BuildLayout(source, this.LineSpacingOffset, scratch, out int count);
            return new StbTextLayout(scratch, count, width);
        }

        public override void DrawString(Graphics g, int x, int y, string text, Color color, FRect clip)
        {
            DrawText(g, x + g.TransX, y + g.TransY, text, color, clip, null, false);
        }

        /// <summary>Prepares the current layers' text layout and glyph atlas on the render thread.</summary>
        public void PrecacheText(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            EnsureActive();
            StbGlyphPosition[] scratch = null;
            try
            {
                for (int i = 0; i < this.layers.Length; i++)
                {
                    FontLayer layer = this.layers[i];
                    if (!this.enabledLayers[i] || layer.Style.Alpha == 0) continue;
                    var layout = GetLayout(layer.Run, new StbTextSource(text.AsSpan()), text, ref scratch);
                    int radius = GetRadius(layer);
                    float inset = layer.Style.Inset;
                    foreach (var position in layout.Glyphs.AsSpan(0, layout.Count))
                    {
                        var metrics = this.data.GetMetrics(position.GlyphIndex);
                        if (metrics.Width == 0 || metrics.Height == 0) continue;
                        if (inset > 0) this.data.GetGlyph(position.GlyphIndex, radius, layer.Style.Smoothing, false, inset);
                        this.data.GetGlyph(position.GlyphIndex, radius, layer.Style.Smoothing, this.legacy && radius > 0);
                    }
                }
            }
            finally
            {
                if (scratch != null) ArrayPool<StbGlyphPosition>.Shared.Return(scratch);
            }
        }

        public override void DrawStringF(Graphics g, float x, float y, string text, Color color, FRect clip)
        {
            DrawText(g, x + g.TransX, y + g.TransY, text, color, clip, null, false);
        }

        public void DrawString(Graphics g, int x, int y, StringBuilder text, Color color)
        {
            DrawText(g, x + g.TransX, y + g.TransY, new StbTextSource(text), null, color, g.ClippingRectangle, null, false);
        }

        public void DrawStringWithoutEffects(Graphics g, int x, int y, string text, Color color, FRect clip)
        {
            DrawText(g, x + g.TransX, y + g.TransY, text, color, clip, null, true);
        }

        public override void DrawStringMatrix(Graphics g, Transform2D matrix, string text, Color color)
        {
            // 与原版 TodDrawStringMatrix（0x511E50）一致：矩阵作用于左侧基线，平移由调用方提供。
            DrawText(g, 0f, 0f, text, color, g.ClippingRectangle, matrix, false);
        }

        public void DrawStringLayer(Graphics g, int x, int y, string text, Color color, int layer)
        {
            DrawText(g, x + g.TransX, y + g.TransY, text, color, g.ClippingRectangle, null, false, layer);
        }

        public void DrawStringMatrixLayer(Graphics g, float x, float y, string text, Color color, int layer, Transform2D matrix)
        {
            DrawText(g, x, y, text, color, g.ClippingRectangle, matrix, false, layer);
        }

        private void DrawText(Graphics g, float x, float y, string text, Color color, FRect clip, Transform2D? matrix, bool withoutEffects, int onlyLayer = -1)
        {
            DrawText(g, x, y, new StbTextSource(text.AsSpan()), text, color, clip, matrix, withoutEffects, onlyLayer);
        }

        private void DrawText(Graphics g, float x, float y, StbTextSource source, string cacheText, Color color, FRect clip, Transform2D? matrix, bool withoutEffects, int onlyLayer = -1)
        {
            EnsureActive();
            if (source.Length == 0 || clip.IsEmpty())
            {
                return;
            }

            g.Context.EndDrawImageTransformed(g, false);
            StbGlyphPosition[] scratch = null;
            StbFontRun previousRun = null;
            StbTextLayout layout = default;
            try
            {
                for (int i = 0; i < this.layers.Length; i++)
                {
                    FontLayer layer = this.layers[i];
                    if (!this.enabledLayers[i] || (onlyLayer >= 0 && i != onlyLayer) || (withoutEffects && i != this.layoutLayer && (layer.Style.Bold > 0f || layer.Style.Inset > 0f)))
                    {
                        continue;
                    }

                    StbFontRun run = layer.Run;
                    Color tint = GetLayerColor(layer.Style, color);
                    if (tint.Alpha == 0)
                    {
                        continue;
                    }

                    int radius = withoutEffects ? 0 : GetRadius(layer);
                    float inset = withoutEffects ? 0f : layer.Style.Inset;
                    float originX = x + layer.Style.OffsetX * this.ScaleX;
                    float originY = y + layer.Style.OffsetY * this.ScaleY;
                    if (this.legacy)
                    {
                        originY += run.Ascent * this.ScaleY - this.Ascent;
                    }

                    if (previousRun != run)
                    {
                        layout = GetLayout(run, source, cacheText, ref scratch);
                        previousRun = run;
                    }

                    ReadOnlySpan<StbGlyphPosition> positions = layout.Glyphs.AsSpan(0, layout.Count);
                    bool smoothing = layer.Style.Smoothing;
                    if (inset > 0f)
                    {
                        DrawGlyphRun(g, positions, originX, originY, new Color(255, 255, 255, tint.Alpha), clip, matrix, radius, smoothing, false, inset);
                    }

                    DrawGlyphRun(g, positions, originX, originY, tint, clip, matrix, radius, smoothing, this.legacy && radius > 0, 0f);
                }
            }
            finally
            {
                if (scratch != null)
                {
                    ArrayPool<StbGlyphPosition>.Shared.Return(scratch);
                }
            }
        }

        private void DrawGlyphRun(Graphics g, ReadOnlySpan<StbGlyphPosition> positions, float originX, float originY, Color tint, FRect clip, Transform2D? matrix, int radius, bool smoothing, bool blackOutline, float inset)
        {
            foreach (StbGlyphPosition position in positions)
            {
                StbGlyphMetrics metrics = this.data.GetMetrics(position.GlyphIndex);
                if (metrics.Width == 0 || metrics.Height == 0)
                {
                    continue;
                }

                StbCachedGlyph glyph = this.data.GetGlyph(position.GlyphIndex, radius, smoothing, blackOutline, inset);
                float gx = originX + (position.X + glyph.X / StbFontData.Resolution) * this.ScaleX;
                float gy = originY + (position.Y + glyph.Y / StbFontData.Resolution) * this.ScaleY;
                float width = glyph.Source.Width / StbFontData.Resolution * this.ScaleX;
                float height = glyph.Source.Height / StbFontData.Resolution * this.ScaleY;
                DrawGlyph(g, glyph, gx, gy, width, height, tint, clip, matrix, smoothing);
            }
        }

        private static void DrawGlyph(Graphics g, StbCachedGlyph glyph, float x, float y, float width, float height, Color color, FRect clip, Transform2D? matrix, bool smoothing)
        {
            float u = (float)glyph.Source.X / glyph.Image.TextureWidth;
            float v = (float)glyph.Source.Y / glyph.Image.TextureHeight;
            float u2 = (float)(glyph.Source.X + glyph.Source.Width) / glyph.Image.TextureWidth;
            float v2 = (float)(glyph.Source.Y + glyph.Source.Height) / glyph.Image.TextureHeight;
            InlineArray4<TriVertex> vertices = new();
            vertices[0] = MakeVertex(x, y, u, v, color, matrix);
            vertices[1] = MakeVertex(x + width, y, u2, v, color, matrix);
            vertices[2] = MakeVertex(x, y + height, u, v2, color, matrix);
            vertices[3] = MakeVertex(x + width, y + height, u2, v2, color, matrix);
            g.DrawTexturedQuad(glyph.Image, vertices, color, (int)g.DrawMode, 0f, 0f, smoothing, clip);
        }

        private static TriVertex MakeVertex(float x, float y, float u, float v, Color color, Transform2D? matrix)
        {
            Vector2 position = new(x, y);
            if (matrix.HasValue)
            {
                position = matrix.Value.Transform(position);
            }

            return new TriVertex(position.X, position.Y, u, v, color.ToInt());
        }

        private static Color GetLayerColor(ResolvedFontLayer style, Color color)
        {
            return new Color(style.FixedRgb ? style.Red : color.Red * style.Red / 255, style.FixedRgb ? style.Green : color.Green * style.Green / 255, style.FixedRgb ? style.Blue : color.Blue * style.Blue / 255, color.Alpha * style.Alpha / 255);
        }

        private int GetRadius(FontLayer layer)
        {
            return (int)Math.Ceiling((this.legacy ? this.legacyStroke : layer.Style.Bold) * StbFontData.Resolution);
        }

        public Rect GetRenderBounds(string text)
        {
            EnsureActive();
            float left = float.PositiveInfinity;
            float top = float.PositiveInfinity;
            float right = float.NegativeInfinity;
            float bottom = float.NegativeInfinity;
            StbGlyphPosition[] scratch = null;
            StbFontRun previousRun = null;
            StbTextLayout layout = default;
            try
            {
                for (int i = 0; i < this.layers.Length; i++)
                {
                    if (!this.enabledLayers[i] || this.layers[i].Style.Alpha == 0)
                    {
                        continue;
                    }

                    FontLayer layer = this.layers[i];
                    int padding = GetRadius(layer) + StbFontData.GetInsetPadding(layer.Style.Inset);
                    float baseline = this.legacy ? layer.Run.Ascent * this.ScaleY - this.Ascent : 0f;
                    if (previousRun != layer.Run)
                    {
                        layout = GetLayout(layer.Run, new StbTextSource(text.AsSpan()), text, ref scratch);
                        previousRun = layer.Run;
                    }

                    foreach (StbGlyphPosition position in layout.Glyphs.AsSpan(0, layout.Count))
                    {
                        StbGlyphMetrics glyph = this.data.GetMetrics(position.GlyphIndex);
                        if (glyph.Width == 0 || glyph.Height == 0)
                        {
                            continue;
                        }

                        float x = (layer.Style.OffsetX + position.X + (glyph.X - padding) / StbFontData.Resolution) * this.ScaleX;
                        float y = baseline + (layer.Style.OffsetY + position.Y + (glyph.Y - padding) / StbFontData.Resolution) * this.ScaleY;
                        float x2 = x + (glyph.Width + padding * 2) / StbFontData.Resolution * this.ScaleX;
                        float y2 = y + (glyph.Height + padding * 2) / StbFontData.Resolution * this.ScaleY;
                        left = Math.Min(left, Math.Min(x, x2));
                        top = Math.Min(top, Math.Min(y, y2));
                        right = Math.Max(right, Math.Max(x, x2));
                        bottom = Math.Max(bottom, Math.Max(y, y2));
                    }
                }
            }
            finally
            {
                if (scratch != null)
                {
                    ArrayPool<StbGlyphPosition>.Shared.Return(scratch);
                }
            }

            if (!float.IsFinite(left))
            {
                return new Rect();
            }

            int originX = (int)Math.Floor(left);
            int originY = (int)Math.Floor(top);
            return new Rect(originX, originY, (int)Math.Ceiling(right) - originX, (int)Math.Ceiling(bottom) - originY);
        }

        public CachedStringInfo GetWordWrappedSubStrings(string text, Rect rectangle)
        {
            (string, int, float, float) key = (text, rectangle.Width, this.ScaleX, this.ScaleY);
            if (this.wrapped.TryGetValue(key, out CachedStringInfo cached))
            {
                return cached;
            }

            List<string> lines = new();
            foreach (string paragraph in text.Replace("\r", string.Empty).Split('\n'))
            {
                string line = string.Empty;
                foreach (string word in paragraph.Split(' '))
                {
                    string candidate = line.Length == 0 ? word : line + " " + word;
                    if (line.Length != 0 && StringWidth(candidate) > rectangle.Width)
                    {
                        lines.Add(line);
                        line = word;
                    }
                    else
                    {
                        line = candidate;
                    }
                }

                lines.Add(line);
            }

            cached = new CachedStringInfo(lines.ToArray(), MeasureString, this.ScaleY);
            if (this.wrapped.Count >= 256)
            {
                this.wrapped.Clear();
            }

            this.wrapped.Add(key, cached);
            return cached;
        }

        private readonly record struct FontLayer(ResolvedFontLayer Style, StbFontRun Run);
    }
}
