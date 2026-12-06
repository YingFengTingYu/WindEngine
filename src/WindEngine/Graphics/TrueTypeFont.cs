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
        private readonly FontFeatureSettings fontFeatures;
        private readonly bool ownsData;
        private FontLayer[] layers;
        private readonly StbFontSource[][] primarySources;
        internal Action OnDisposed { get; set; }

        private bool[] enabledLayers;
        private readonly int layoutLayer;
        private readonly bool legacy;
        private readonly int legacyStroke;
        private readonly Dictionary<(string, int, float, float, int, int, int, int, TextParagraphDirection, DictionaryLineBreaks), TextLayout> wrapped = new();
        private bool disposed;
        public float ScaleX = 1f;
        public float ScaleY = 1f;
        public int CharacterOffsetMagic;
        public string SpaceChar = "k";
        public bool StringWidthCachingEnabled = true;
        internal TrueTypeFont(float size, int stroke, FontStyleDefinition definition, Func<string, ReadOnlyMemory<byte>> readFont, StbFontData sharedData = null) : this(size, stroke, definition, sharedData, sharedData == null, readFont, null)
        {
        }

        internal TrueTypeFont(float size, int stroke, FontStyleDefinition definition, StbFontData sharedData, Func<string, StbFontFace> readFace, StbFontFace[] defaultFaces = null, Func<string, StbFontSource[]> readSourceChain = null, IReadOnlyDictionary<string, bool> features = null, IReadOnlyDictionary<string, int> featureValues = null) : this(size, stroke, definition, sharedData, false, null, readFace, defaultFaces, readSourceChain, features, featureValues)
        {
        }

        private TrueTypeFont(float size, int stroke, FontStyleDefinition definition, StbFontData fontData, bool ownsData, Func<string, ReadOnlyMemory<byte>> readFont, Func<string, StbFontFace> readFace, StbFontFace[] defaultFaces = null, Func<string, StbFontSource[]> readSourceChain = null, IReadOnlyDictionary<string, bool> features = null, IReadOnlyDictionary<string, int> featureValues = null)
        {
            fontFeatures = FontFeatureSettings.Create(definition?.Features, features, definition?.FeatureValues, featureValues);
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

                    StbFontRun run = this.data.GetRun(faceBuffer.AsSpan(0, faceCount), style.Size * StbFontData.Resolution, style.Spacing, this.legacy, sourceScales[..faceCount], features: fontFeatures);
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
            ClearLayoutCache();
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

        internal int LayoutVersion { get; private set; }
        public override int MetricsVersion => HashCode.Combine(base.MetricsVersion, LayoutVersion, ScaleX, ScaleY, CharacterOffsetMagic);
        internal void ClearLayoutCache()
        {
            ClearBlockCache();
            wrapped.Clear();
            lastVertical = null;
            verticalKey = default;
            LayoutVersion++;
        }

        internal bool CanCacheTextLayout(string text) => StringWidthCachingEnabled && text.Length <= 4096;

        internal void ReplaceFallbackFaces(FontFallbackChain fallbacks, string language = null)
        {
            if (this.disposed)
            {
                return;
            }

            var replacement = new FontLayer[this.layers.Length];
            for (int index = 0; index < replacement.Length; index++)
            {
                ResolvedFontLayer style = this.layers[index].Style;
                List<StbFontSource> sources = new(this.primarySources[index]);
                if (sources.Count == 0) sources.Add(new(fallbacks.Get(0), 1f));
                StbFontRun run = data.GetRun(sources.Select(s => s.Face).ToArray(), style.Size * StbFontData.Resolution,
                    style.Spacing, legacy, sources.Select(s => s.Scale).ToArray(), language, fallbacks, fontFeatures);
                replacement[index] = new FontLayer(style, run);
            }

            this.layers = replacement;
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
            if (this.enabledLayers[layer] == enabled) return;
            var replacement = (bool[])this.enabledLayers.Clone();
            replacement[layer] = enabled;
            this.enabledLayers = replacement;
            ClearLayoutCache();
        }

        public float MeasureTextWidth(string text) => NaturalLayout(text).Width;

        public float MeasureTextWidth(string text, IReadOnlyList<TextFeatureRange> features) => LayoutText(text, features).Width;

        /// <summary>Lays out horizontal text using OpenType values at original UTF-16 ranges.</summary>
        public TextLayout LayoutText(string text, IReadOnlyList<TextFeatureRange> features, float width = float.PositiveInfinity,
            bool wrap = true, int maxLines = int.MaxValue, TextAlignment alignment = TextAlignment.Left, TextTrimming trimming = TextTrimming.None,
            float? lineSpacing = null, TextParagraphDirection? paragraphDirection = null)
        {
            EnsureActive();
            var ranges = TextFeatureSlice.Create(features, text?.Length ?? 0);
            return LayoutBlock(text, width, wrap, maxLines, alignment, trimming, lineSpacing ?? LayoutLineSpacing,
                direction: paragraphDirection, features: ranges);
        }

        private TextLayout NaturalLayout(string text)
        {
            EnsureActive();
            return LayoutText(text);
        }

        internal override float LayoutAscent => Ascent * ScaleY;
        internal override float LayoutHeight => Height * ScaleY;
        internal override float LayoutLineSpacing => (layers[layoutLayer].Run.LineHeight + LineSpacingOffset) * ScaleY;

        private sealed class GlyphRun(TrueTypeFont font, string text, bool? rtl, StbTextLayout[] shapes, FontLayer[] layers, float sx, float sy)
            : PreparedTextRun(font, text, rtl, Math.Max(0, shapes[font.layoutLayer].Width * sx),
                new TextHitMap(shapes[font.layoutLayer].Cells.Select(c => c with { Left = c.Left * sx, Right = c.Right * sx }),
                    source: text, rightToLeft: rtl == true))
        {
            internal StbTextLayout[] Shapes { get; } = shapes;
            internal FontLayer[] Layers { get; } = layers;
            internal bool[] EnabledLayers { get; } = font.enabledLayers;
            internal int Ascent { get; } = font.Ascent;
            internal Vector2 Scale { get; } = new(sx, sy);
            internal override int PaintLayerCount => Layers.Length;

            internal override void Draw(Graphics g, float x, float baseline, Color color, float scaleX = 1, float scaleY = 1) =>
                DrawLayer(g, x, baseline, color, -1, scaleX, scaleY);

            internal override void DrawLayer(Graphics g, float x, float baseline, Color color, int layer, float scaleX = 1, float scaleY = 1) =>
                font.DrawPreparedText(g, x + g.TransX, baseline + g.TransY, this, color, new(Scale.X * scaleX, Scale.Y * scaleY), layer);

            internal override void DrawColored(Graphics g, float x, float baseline, ReadOnlySpan<TextColorChange> colors) =>
                DrawColoredLayer(g, x, baseline, colors, -1);

            internal override void DrawColoredLayer(Graphics g, float x, float baseline, ReadOnlySpan<TextColorChange> colors, int layer) =>
                font.DrawPreparedText(g, x + g.TransX, baseline + g.TransY, this, colors[0].Color, Scale, layer, colors);
        }

        internal readonly record struct JustificationGap(int Offset, int OwnerStart);

        internal static JustificationGap[] JustificationGaps(TextFragment fragment, ReadOnlySpan<int> boundaries)
        {
            if (fragment.Prepared is not GlyphRun run || run.Scale.X <= 0) return [];
            int start = fragment.SourceOffset, end = start + fragment.Text.Length;
            int first = LowerBound(boundaries, start + 1);
            var candidates = boundaries[first..LowerBound(boundaries, end)];
            if (candidates.IsEmpty) return [];
            var cells = run.HitMap.Cells.Where(c => c.Right > c.Left).OrderBy(c => c.Start).ToArray();
            if (cells.Length < 2) return [];

            var blocked = new bool[candidates.Length];
            foreach (var shape in run.Shapes)
                foreach (var glyph in shape.Glyphs.AsSpan(0, shape.Count))
                {
                    int lo = glyph.Source, hi = glyph.SourceEnd;
                    if (glyph.AttachmentSource >= 0)
                    {
                        lo = Math.Min(lo, glyph.AttachmentSource);
                        hi = Math.Max(hi, glyph.AttachmentSource + 1);
                    }
                    // Never put space inside a ligature or between a mark and its base.
                    if (hi - lo < 2) continue;
                    for (int i = LowerBound(candidates, start + lo + 1); i < candidates.Length && candidates[i] < start + hi; i++)
                        blocked[i] = true;
                }

            var gaps = new List<JustificationGap>();
            int next = 0;
            for (int i = 0; i < candidates.Length; i++)
            {
                if (blocked[i]) continue;
                int offset = candidates[i] - start;
                while (next < cells.Length && cells[next].End <= offset) next++;
                if (next == cells.Length) break;
                if (next > 0 && cells[next].Start >= offset && (gaps.Count == 0 || gaps[^1].OwnerStart != cells[next - 1].Start))
                    gaps.Add(new(offset, cells[next - 1].Start));
            }
            return gaps.ToArray();
        }

        internal static PreparedTextRun ExpandRun(PreparedTextRun prepared, JustificationGap[] gaps, float extra)
        {
            var run = (GlyphRun)prepared;
            float unit = extra / run.Scale.X;
            bool rtl = run.RightToLeft == true;
            int[] offsets = Array.ConvertAll(gaps, gap => gap.Offset);
            var owners = gaps.Select(gap => gap.OwnerStart).ToHashSet();
            var shapes = new StbTextLayout[run.Shapes.Length];
            for (int i = 0; i < shapes.Length; i++)
            {
                var shape = run.Shapes[i];
                if (i > 0 && run.Layers[i].Run == run.Layers[i - 1].Run)
                {
                    shapes[i] = shapes[i - 1];
                    continue;
                }
                var glyphs = new StbGlyphPosition[shape.Count];
                for (int j = 0; j < glyphs.Length; j++)
                {
                    var glyph = shape.Glyphs[j];
                    int source = glyph.AttachmentSource >= 0 ? glyph.AttachmentSource : glyph.Source;
                    glyphs[j] = glyph with { X = glyph.X + Shift(LowerBound(offsets, source + 1)) };
                }
                var cells = new TextCell[shape.Cells.Length];
                for (int j = 0; j < cells.Length; j++)
                {
                    var cell = shape.Cells[j];
                    int after = LowerBound(offsets, cell.Start + 1);
                    float shift = Shift(after);
                    float expansion = owners.Contains(cell.Start) ? unit : 0;
                    if (cell.Left == cell.Right && after < gaps.Length && cell.Start > gaps[after].OwnerStart && cell.End <= offsets[after])
                        shift += rtl ? -unit : unit;
                    cells[j] = cell with { Left = cell.Left + shift - (rtl ? expansion : 0),
                        Right = cell.Right + shift + (rtl ? 0 : expansion) };
                }
                shapes[i] = shape with { Glyphs = glyphs, Cells = cells, Width = shape.Width + unit * gaps.Length };
            }
            return new GlyphRun((TrueTypeFont)run.Font, run.Text, run.RightToLeft, shapes, run.Layers, run.Scale.X, run.Scale.Y);

            float Shift(int precedingGaps) => unit * (rtl ? gaps.Length - precedingGaps : precedingGaps);
        }

        private static int LowerBound(ReadOnlySpan<int> sorted, int value)
        {
            int index = sorted.BinarySearch(value);
            return index < 0 ? ~index : index;
        }

        internal override PreparedTextRun PrepareRun(string text, bool? rightToLeft, float pen) => PrepareRun(text, rightToLeft, pen, default);

        internal PreparedTextRun PrepareRun(string text, bool? rightToLeft, float pen, TextFeatureSlice ranges)
        {
            EnsureActive();
            if (text == "\t") return base.PrepareRun(text, rightToLeft, pen);
            var layers = this.layers;
            var shapes = new StbTextLayout[layers.Length];
            for (int i = 0; i < layers.Length; i++)
                shapes[i] = i > 0 && layers[i].Run == layers[i - 1].Run ? shapes[i - 1] : GetLayout(layers[i].Run, text, rightToLeft, ranges);
            return new GlyphRun(this, text, rightToLeft, shapes, layers, ScaleX, ScaleY);
        }

        internal override float RunSpacing => layers[layoutLayer].Run.Spacing * ScaleX;
        internal override float TabInterval => ScaleX > 0 ? Math.Max(0, layers[layoutLayer].Run.TabInterval * ScaleX - 4f * CharacterOffsetMagic) : 0;
        protected internal override float MeasureRun(string text, bool? rightToLeft) => MeasureRun(text, rightToLeft, default);

        internal float MeasureRun(string text, bool? rightToLeft, TextFeatureSlice ranges)
        {
            EnsureActive();
            if (string.IsNullOrEmpty(text))
            {
                return 0f;
            }

            return Math.Max(0, MeasureLayout(text, rightToLeft, ranges).Width * ScaleX);
        }

        internal int PendingContextStart(string text, int start, int end, bool? rightToLeft, TextFeatureSlice ranges = default)
        {
            var layout = MeasureLayout(text[start..end], rightToLeft, ranges);
            return layout.PendingContextStart == int.MaxValue ? int.MaxValue : start + layout.PendingContextStart;
        }

        private StbTextLayout MeasureLayout(string text, bool? rightToLeft, TextFeatureSlice ranges)
        {
            var run = layers[layoutLayer].Run;
            return GetLayout(ranges.Empty ? run.ForMeasurement() : run, text, rightToLeft, ranges);
        }

        public float MeasureTextWidth(ReadOnlySpan<char> text) => MeasureTextWidth(text.ToString());
        internal override float MeasureRange(string text, int start, int end) => MeasureRun(text[start..end], null);

        public override int StringWidth(string text) => (int)Math.Ceiling(MeasureTextWidth(text));

        public int StringWidth(StringBuilder text) => StringWidth(text?.ToString());

        public override TextHitMap GetTextHitMap(string line)
        {
            var rows = NaturalLayout(line).Lines;
            if (rows.Count == 0) return TextLayoutLine.EmptyMap;
            if (rows.Count == 1) return rows[0].HitMap;
            // The legacy one-dimensional map uses original offsets even for callers passing multiple lines.
            return new(rows.SelectMany(row => row.HitMap.Cells.Select(cell => cell with
                { Start = cell.Start + row.Start, End = cell.End + row.Start })));
        }

        protected internal override TextHitMap GetTextHitMap(string line, bool? rightToLeft)
        {
            EnsureActive();
            var layout = GetLayout(layers[layoutLayer].Run, line ?? string.Empty, rightToLeft);
            return new(layout.Cells.Select(c => c with { Left = c.Left * ScaleX, Right = c.Right * ScaleX }),
                source: line, rightToLeft: rightToLeft == true);
        }

        public Vector2 MeasureString(string text)
        {
            var layout = NaturalLayout(text);
            return new(MathF.Ceiling(layout.Width), MathF.Ceiling(layout.Height));
        }

        public int StringHeight(string text)
        {
            EnsureActive();
            if (string.IsNullOrEmpty(text)) return 0;
            float height = FindCachedNaturalLayout(text)?.Height ??
                ((TextLineBreaker.HardLines(text).Count() - 1) * LayoutLineSpacing + LayoutHeight);
            return (int)Math.Ceiling(height);
        }

        public override int CharWidth(char character)
        {
            return char.IsSurrogate(character) ? 0 : RuneWidth(new Rune(character));
        }

        public override int RuneWidth(Rune rune)
        {
            return (int)Math.Ceiling(RuneAdvance(rune, null));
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
            if (HasNoAdvance(current)) return 0;
            if (current.Value == '\t') return TabInterval;
            string value = current.ToString();
            if (previous is not { } prior || prior.Value == '\t' || HasNoAdvance(prior)) return MeasureRun(value, null);
            string before = prior.ToString();
            return MeasureRun(before + value, null) - MeasureRun(before, null);
        }

        private static bool HasNoAdvance(Rune rune) => UnicodeTextData.DefaultIgnorable(rune.Value) ||
            (rune.IsBmp && TextLineBreaker.IsHardBreak((char)rune.Value));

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

        private StbTextLayout GetLayout(StbFontRun run, string text, bool? rightToLeft = null, TextFeatureSlice ranges = default) =>
            run.Shape(text, LineSpacingOffset, StringWidthCachingEnabled, rightToLeft, ScaleX > 0 ? CharacterOffsetMagic / ScaleX : 0, ranges);

        public override void DrawString(Graphics g, int x, int y, string text, Color color, FRect clip)
        {
            DrawText(g, x + g.TransX, y + g.TransY, text, color, clip, null, false);
        }

        /// <summary>Prepares the current layers' text layout and glyph atlas on the render thread.</summary>
        public void PrecacheText(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            var lines = NaturalLayout(text).Lines;
            for (int row = 0; row < lines.Count; row++)
            {
                var fragments = lines[row].Fragments;
                for (int index = 0; index < fragments.Count; index++)
                    if (fragments[index].Prepared is GlyphRun run) PrecacheRun(run);
            }
        }

        private void PrecacheRun(GlyphRun run)
        {
            for (int i = 0; i < run.Layers.Length; i++)
            {
                FontLayer layer = run.Layers[i];
                if (!run.EnabledLayers[i] || layer.Style.Alpha == 0) continue;
                var layout = run.Shapes[i];
                int radius = GetRadius(layer);
                float inset = layer.Style.Inset;
                Color tint = GetLayerColor(layer.Style, Color.White);
                foreach (var position in layout.Glyphs.AsSpan(0, layout.Count))
                {
                    var metrics = data.GetMetrics(position.GlyphIndex);
                    if (metrics.Width == 0 || metrics.Height == 0) continue;
                    if (inset > 0)
                    {
                        var rim = RasterMetrics(position.GlyphIndex, metrics, radius, inset, scale: run.Scale);
                        data.GetGlyph(rim.Index, rim.Radius, layer.Style.Smoothing, false, rim.Inset, false);
                    }
                    var raster = RasterMetrics(position.GlyphIndex, metrics, radius, 0, scale: run.Scale);
                    data.GetGlyph(raster.Index, raster.Radius, layer.Style.Smoothing, legacy && radius > 0, intrinsicColor: i == layoutLayer, foreground: tint);
                }
            }
        }

        public override void DrawStringF(Graphics g, float x, float y, string text, Color color, FRect clip)
        {
            DrawText(g, x + g.TransX, y + g.TransY, text, color, clip, null, false);
        }

        protected internal override void DrawRun(Graphics g, float x, float y, string text, Color color, FRect clip, bool? rightToLeft) =>
            DrawText(g, x + g.TransX, y + g.TransY, text, color, clip, null, false, rightToLeft: rightToLeft);

        public void DrawString(Graphics g, int x, int y, StringBuilder text, Color color)
        {
            DrawText(g, x + g.TransX, y + g.TransY, text?.ToString(), color, g.ClippingRectangle, null, false);
        }

        public void DrawStringWithoutEffects(Graphics g, int x, int y, string text, Color color, FRect clip)
        {
            DrawText(g, x + g.TransX, y + g.TransY, text, color, clip, null, true);
        }

        private (string Text, float Limit, int Count, VerticalColumnOrder Order, TextTrimming Trim, int Revision,
            TextFeatureSlice Features, DictionaryLineBreaks Breaks) verticalKey;
        private VerticalTextLayout lastVertical;

        public VerticalTextLayout LayoutVerticalText(string text, float maxHeight = float.PositiveInfinity,
            int maxColumns = int.MaxValue, VerticalColumnOrder order = VerticalColumnOrder.RightToLeft, TextTrimming trimming = TextTrimming.None) =>
            LayoutVerticalText(text, default(TextFeatureSlice), maxHeight, maxColumns, order, trimming);

        public VerticalTextLayout LayoutVerticalText(string text, IReadOnlyList<TextFeatureRange> features, float maxHeight = float.PositiveInfinity,
            int maxColumns = int.MaxValue, VerticalColumnOrder order = VerticalColumnOrder.RightToLeft, TextTrimming trimming = TextTrimming.None) =>
            LayoutVerticalText(text, TextFeatureSlice.Create(features, text?.Length ?? 0), maxHeight, maxColumns, order, trimming);

        internal VerticalTextLayout LayoutVerticalText(string text, TextFeatureSlice features, float maxHeight,
            int maxColumns, VerticalColumnOrder order, TextTrimming trimming, DictionaryLineBreaks inheritedBreaks = null)
        {
            EnsureActive();
            text ??= string.Empty;
            var dictionaryBreaks = DictionaryBreaks ?? inheritedBreaks ?? DictionaryLineBreaks.Standalone;
            var key = (text, maxHeight, maxColumns, order, trimming, MetricsVersion, features, dictionaryBreaks);
            bool cache = CanCacheTextLayout(text);
            if (cache && lastVertical != null && verticalKey.Equals(key)) return lastVertical;
            float limit = Math.Max(0, maxHeight / Math.Max(ScaleY, float.Epsilon));
            float reduction = ScaleY > 0 ? CharacterOffsetMagic / ScaleY : 0;
            var bodyRun = layers[layoutLayer].Run;
            var body = bodyRun.Vertical(text, limit, LineSpacingOffset, maxColumns, order, trimming, cache, reduction, dictionaryBreaks, features);
            var shapes = new VerticalGlyphLayout[layers.Length];
            for (int i = 0; i < layers.Length; i++)
            {
                var run = layers[i].Run;
                shapes[i] = run == bodyRun ? body :
                    i > 0 && run == layers[i - 1].Run ? shapes[i - 1] : run.AlignVerticalLayer(text, body, reduction, features);
            }
            var result = new VerticalTextLayout(this, shapes, layoutLayer, enabledLayers, new(ScaleX, ScaleY));
            if (cache) { verticalKey = key; lastVertical = result; }
            return result;
        }

        public Vector2 MeasureVerticalText(string text, float maxHeight = float.PositiveInfinity,
            int maxColumns = int.MaxValue, VerticalColumnOrder order = VerticalColumnOrder.RightToLeft, TextTrimming trimming = TextTrimming.None)
        {
            var layout = LayoutVerticalText(text, maxHeight, maxColumns, order, trimming);
            return new(layout.Width, layout.Height);
        }

        public Vector2 MeasureVerticalText(string text, IReadOnlyList<TextFeatureRange> features, float maxHeight = float.PositiveInfinity,
            int maxColumns = int.MaxValue, VerticalColumnOrder order = VerticalColumnOrder.RightToLeft, TextTrimming trimming = TextTrimming.None)
        {
            var layout = LayoutVerticalText(text, features, maxHeight, maxColumns, order, trimming);
            return new(layout.Width, layout.Height);
        }

        public void DrawVerticalString(Graphics g, string text, float x, float y, Color color, float maxHeight = float.PositiveInfinity,
            int maxColumns = int.MaxValue, VerticalColumnOrder order = VerticalColumnOrder.RightToLeft, TextTrimming trimming = TextTrimming.None)
        {
            EnsureActive();
            if (string.IsNullOrEmpty(text) || maxColumns <= 0 || g.ClippingRectangle.IsEmpty()) return;
            DrawVertical(g, LayoutVerticalText(text, maxHeight, maxColumns, order, trimming), x, y, color);
        }

        internal void DrawVertical(Graphics g, VerticalTextLayout prepared, float x, float y, Color color, float sx = 1, float sy = 1)
        {
            EnsureActive();
            if (g.ClippingRectangle.IsEmpty()) return;
            Vector2 scale = new(prepared.Scale.X * sx, prepared.Scale.Y * sy);
            g.Context.EndDrawImageTransformed(g, false);
            for (int i = 0; i < layers.Length; i++)
            {
                var layer = layers[i];
                if (!prepared.EnabledLayers[i] || layer.Style.Alpha == 0) continue;
                var layout = prepared.Layers[i];
                float left = x + g.TransX + layer.Style.OffsetX * scale.X, top = y + g.TransY + layer.Style.OffsetY * scale.Y;
                Color tint = GetLayerColor(layer.Style, color);
                int radius = GetRadius(layer);
                if (layer.Style.Inset > 0)
                    DrawGlyphRun(g, layout.Glyphs, left, top, new Color(255, 255, 255, tint.Alpha), g.ClippingRectangle,
                        null, radius, layer.Style.Smoothing, false, layer.Style.Inset, scale: scale);
                DrawGlyphRun(g, layout.Glyphs, left, top, tint, g.ClippingRectangle, null, radius, layer.Style.Smoothing,
                    legacy && radius > 0, 0, i == layoutLayer, scale: scale);
            }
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

        private void DrawText(Graphics g, float x, float y, string text, Color color, FRect clip, Transform2D? matrix, bool withoutEffects,
            int onlyLayer = -1, bool? rightToLeft = null)
        {
            EnsureActive();
            if (string.IsNullOrEmpty(text) || clip.IsEmpty() || color.Alpha == 0) return;

            g.Context.EndDrawImageTransformed(g, false);
            if (rightToLeft.HasValue)
            {
                if (PrepareRun(text, rightToLeft, 0) is GlyphRun run)
                    DrawLayers(g, x, y, run, color, clip, run.Scale, matrix, withoutEffects, onlyLayer);
                return;
            }

            var layout = LayoutText(text);
            int first = onlyLayer < 0 ? 0 : onlyLayer;
            int end = onlyLayer < 0 ? layout.PaintLayerCount : Math.Min(onlyLayer + 1, layout.PaintLayerCount);
            for (int layer = first; layer < end; layer++)
            for (int i = 0; i < layout.Lines.Count; i++)
            {
                var line = layout.Lines[i];
                for (int j = 0; j < line.Fragments.Count; j++)
                {
                    var fragment = line.Fragments[j];
                    if (fragment.Prepared is GlyphRun run)
                        DrawLayers(g, x + fragment.X, y + line.Top, run, color, clip, run.Scale, matrix, withoutEffects, layer);
                }
            }
        }

        private void DrawPreparedText(Graphics g, float x, float y, GlyphRun run, Color color, Vector2 scale, int layer,
            ReadOnlySpan<TextColorChange> colors = default)
        {
            EnsureActive();
            FRect clip = g.ClippingRectangle;
            if (clip.IsEmpty() || (colors.IsEmpty && color.Alpha == 0)) return;
            g.Context.EndDrawImageTransformed(g, false);
            DrawLayers(g, x, y, run, color, clip, scale, onlyLayer: layer, colors: colors);
        }

        private void DrawLayers(Graphics g, float x, float y, GlyphRun run, Color color, FRect clip, Vector2 scale,
            Transform2D? matrix = null, bool withoutEffects = false, int onlyLayer = -1, ReadOnlySpan<TextColorChange> colors = default)
        {
            TextCell[] previousCells = null;
            TextHitMap colorMap = null;
            int first = onlyLayer < 0 ? 0 : onlyLayer;
            int end = onlyLayer < 0 ? run.Layers.Length : Math.Min(onlyLayer + 1, run.Layers.Length);
            for (int i = first; i < end; i++)
            {
                FontLayer layer = run.Layers[i];
                if (!run.EnabledLayers[i] || (withoutEffects && i != this.layoutLayer && (layer.Style.Bold > 0f || layer.Style.Inset > 0f)))
                {
                    continue;
                }

                Color tint = GetLayerColor(layer.Style, color);
                if (layer.Style.Alpha == 0 || (colors.IsEmpty && tint.Alpha == 0))
                {
                    continue;
                }

                int radius = withoutEffects ? 0 : GetRadius(layer);
                float inset = withoutEffects ? 0f : layer.Style.Inset;
                Vector2 origin = GetLayerOrigin(run, layer, x, y, scale);
                var layout = run.Shapes[i];
                if (!colors.IsEmpty && layout.Cells != previousCells)
                {
                    colorMap = new(layout.Cells);
                    previousCells = layout.Cells;
                }
                ReadOnlySpan<StbGlyphPosition> positions = layout.Glyphs.AsSpan(0, layout.Count);
                bool smoothing = layer.Style.Smoothing;
                if (inset > 0f)
                {
                    DrawGlyphRun(g, positions, origin.X, origin.Y, new Color(255, 255, 255, tint.Alpha), clip, matrix, radius, smoothing, false, inset,
                        scale: scale, colors: colors, colorMap: colorMap, style: layer.Style, rtl: run.RightToLeft == true);
                }

                DrawGlyphRun(g, positions, origin.X, origin.Y, tint, clip, matrix, radius, smoothing, this.legacy && radius > 0, 0f, i == layoutLayer,
                    scale: scale, colors: colors, colorMap: colorMap, style: layer.Style, rtl: run.RightToLeft == true);
            }
        }

        private Vector2 GetLayerOrigin(GlyphRun run, FontLayer layer, float x, float y, Vector2 scale)
        {
            float originY = y + layer.Style.OffsetY * scale.Y;
            if (legacy) originY += (layer.Run.Ascent - run.Ascent) * scale.Y;
            return new(x + layer.Style.OffsetX * scale.X, originY);
        }

        private void DrawGlyphRun(Graphics g, ReadOnlySpan<StbGlyphPosition> positions, float originX, float originY, Color tint, FRect clip,
            Transform2D? matrix, int radius, bool smoothing, bool blackOutline, float inset, bool usePalette = false, Vector2? scale = null,
            ReadOnlySpan<TextColorChange> colors = default, TextHitMap colorMap = null, ResolvedFontLayer style = null, bool rtl = false)
        {
            foreach (StbGlyphPosition position in positions)
            {
                StbGlyphMetrics metrics = this.data.GetMetrics(position.GlyphIndex);
                if (metrics.Width == 0 || metrics.Height == 0)
                {
                    continue;
                }

                var raster = RasterMetrics(position.GlyphIndex, metrics, radius, inset, matrix, scale);
                float sx = scale?.X ?? ScaleX, sy = scale?.Y ?? ScaleY;
                if (colors.IsEmpty) Paint(tint, clip);
                else
                {
                    for (int i = TextColorChange.Find(colors, position.Source); i < colors.Length; i++)
                    {
                        int end = i + 1 < colors.Length ? colors[i + 1].Start : int.MaxValue;
                        var partClip = TextColorChange.Clip(clip, originX, sx, rtl, colorMap,
                            position.Source, position.SourceEnd, colors[i].Start, end);
                        Color partColor = GetLayerColor(style, colors[i].Color);
                        if (inset > 0) partColor = new(255, 255, 255, partColor.Alpha);
                        if (partColor.Alpha != 0 && !partClip.IsEmpty()) Paint(partColor, partClip);
                        if (end >= position.SourceEnd) break;
                    }
                }

                void Paint(Color tint, FRect clip)
                {
                    float resolution = raster.Resolution;
                    StbCachedGlyph glyph = this.data.GetGlyph(raster.Index, raster.Radius, smoothing, blackOutline, raster.Inset, usePalette, tint);
                    float gx = originX + (position.X + glyph.X / resolution) * sx;
                    float gy = originY + (position.Y + glyph.Y / resolution) * sy;
                    float width = glyph.Source.Width / resolution * sx;
                    float height = glyph.Source.Height / resolution * sy;
                    Color color = usePalette && metrics.HasColor ? new Color(255, 255, 255, tint.Alpha)
                        : usePalette && position.PaletteColor is { } palette
                        ? new Color(palette.Red, palette.Green, palette.Blue, palette.Alpha * tint.Alpha / 255) : tint;
                    if (position.Clockwise)
                    {
                        gx = originX + (position.X - (glyph.Y + glyph.Source.Height) / resolution) * sx;
                        gy = originY + (position.Y + glyph.X / resolution) * sy;
                        width = glyph.Source.Height / resolution * sx;
                        height = glyph.Source.Width / resolution * sy;
                    }
                    DrawGlyph(g, glyph, gx, gy, width, height, color, clip, matrix, smoothing, position.Clockwise);
                }
            }
        }

        private (int Index, int Radius, float Inset, float Resolution) RasterMetrics(int index, StbGlyphMetrics metrics, int radius, float inset, Transform2D? matrix = null, Vector2? scale = null)
        {
            float xZoom = Math.Abs(scale?.X ?? ScaleX), yZoom = Math.Abs(scale?.Y ?? ScaleY);
            if (matrix is { } m)
            {
                xZoom *= float.Hypot(m.M00, m.M10);
                yZoom *= float.Hypot(m.M01, m.M11);
            }
            float zoom = metrics.Bitmap.Exists ? 1 : Math.Clamp(MathF.Ceiling(Math.Max(xZoom, yZoom)), 1, 16);
            int pad = 2 * (radius + StbFontData.GetInsetPadding(inset));
            zoom = Math.Min(zoom, Math.Min((data.AtlasWidthLimit - 6f) / (metrics.Width + pad + 1),
                (data.AtlasHeightLimit - 6f) / (metrics.Height + pad + 1)));
            if (zoom == 1) return (index, radius, inset, StbFontData.Resolution);
            return (data.GetMetricIndex(metrics.Face, metrics.GlyphId, metrics.Pixels * zoom, metrics.Presentation,
                    metrics.BitmapPixels, metrics.VerticalBitmap),
                (int)MathF.Round(radius * zoom), inset * zoom, StbFontData.Resolution * zoom);
        }

        private static void DrawGlyph(Graphics g, StbCachedGlyph glyph, float x, float y, float width, float height, Color color, FRect clip, Transform2D? matrix, bool smoothing, bool clockwise)
        {
            float u = (float)glyph.Source.X / glyph.Image.TextureWidth;
            float v = (float)glyph.Source.Y / glyph.Image.TextureHeight;
            float u2 = (float)(glyph.Source.X + glyph.Source.Width) / glyph.Image.TextureWidth;
            float v2 = (float)(glyph.Source.Y + glyph.Source.Height) / glyph.Image.TextureHeight;
            InlineArray4<TriVertex> vertices = new();
            vertices[0] = MakeVertex(x, y, u, clockwise ? v2 : v, color, matrix);
            vertices[1] = MakeVertex(x + width, y, clockwise ? u : u2, v, color, matrix);
            vertices[2] = MakeVertex(x, y + height, clockwise ? u2 : u, v2, color, matrix);
            vertices[3] = MakeVertex(x + width, y + height, u2, clockwise ? v : v2, color, matrix);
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
            var lines = NaturalLayout(text).Lines;
            float left = float.PositiveInfinity;
            float top = float.PositiveInfinity;
            float right = float.NegativeInfinity;
            float bottom = float.NegativeInfinity;

            void Include(StbGlyphPosition position, StbGlyphMetrics glyph, Vector2 origin, Vector2 scale, int radius, float inset)
            {
                var raster = RasterMetrics(position.GlyphIndex, glyph, radius, inset, scale: scale);
                if (raster.Index != position.GlyphIndex) glyph = data.GetMetrics(raster.Index);
                int padding = raster.Radius + StbFontData.GetInsetPadding(raster.Inset);
                float x = origin.X + (position.X + (glyph.X - padding) / raster.Resolution) * scale.X;
                float y = origin.Y + (position.Y + (glyph.Y - padding) / raster.Resolution) * scale.Y;
                float x2 = x + (glyph.Width + padding * 2) / raster.Resolution * scale.X;
                float y2 = y + (glyph.Height + padding * 2) / raster.Resolution * scale.Y;
                left = Math.Min(left, Math.Min(x, x2));
                top = Math.Min(top, Math.Min(y, y2));
                right = Math.Max(right, Math.Max(x, x2));
                bottom = Math.Max(bottom, Math.Max(y, y2));
            }

            for (int row = 0; row < lines.Count; row++)
            {
                var line = lines[row];
                for (int index = 0; index < line.Fragments.Count; index++)
                {
                    var fragment = line.Fragments[index];
                    if (fragment.Prepared is not GlyphRun run) continue;
                    for (int i = 0; i < run.Layers.Length; i++)
                    {
                        FontLayer layer = run.Layers[i];
                        if (!run.EnabledLayers[i] || layer.Style.Alpha == 0) continue;
                        int radius = GetRadius(layer);
                        Vector2 origin = GetLayerOrigin(run, layer, fragment.X, line.Top, run.Scale);
                        var layout = run.Shapes[i];
                        foreach (var position in layout.Glyphs.AsSpan(0, layout.Count))
                        {
                            var glyph = data.GetMetrics(position.GlyphIndex);
                            if (glyph.Width == 0 || glyph.Height == 0) continue;
                            if (layer.Style.Inset > 0)
                                Include(position, glyph, origin, run.Scale, radius, layer.Style.Inset);
                            Include(position, glyph, origin, run.Scale, radius, 0);
                        }
                    }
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

        /// <summary>Returns caller-owned line and size arrays with a shared, read-only positioned layout.</summary>
        public CachedStringInfo GetWordWrappedSubStrings(string text, Rect rectangle)
        {
            EnsureActive();
            text ??= string.Empty;
            if (!CanCacheTextLayout(text)) return new(LayoutText(text, rectangle.Width));
            var key = (text, rectangle.Width, ScaleX, ScaleY, LineSpacingOffset, CharacterOffsetMagic, Ascent, Height, ParagraphDirection,
                DictionaryBreaks ?? DictionaryLineBreaks.Standalone);
            if (this.wrapped.TryGetValue(key, out TextLayout cached))
            {
                return new(cached);
            }

            var layout = LayoutText(text, rectangle.Width);
            if (this.wrapped.Count >= 256)
            {
                this.wrapped.Clear();
            }

            this.wrapped.Add(key, layout);
            return new(layout);
        }

        private readonly record struct FontLayer(ResolvedFontLayer Style, StbFontRun Run);
    }
}
