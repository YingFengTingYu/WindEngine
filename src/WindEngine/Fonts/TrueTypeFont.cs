using WindEngine.Graphics.Drawing;
using System;
using System.Collections.Generic;
using System.Text;
using WindEngine.Fonts.Drawing;
using WindEngine.Fonts.Sources;
using WindEngine.Text;
using WindEngine.Text.Vertical;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Layout;
using WindEngine.Text.Shaping;
using WindEngine.Text.Unicode;

namespace WindEngine.Fonts
{
    public sealed class TrueTypeFont : Font
    {
        private readonly FontCache data;
        private readonly FontFeatureSettings fontFeatures;
        private FontLayer[] layers;
        private readonly FontSource[][] primarySources;
        internal Action OnDisposed { get; set; }

        private bool[] enabledLayers;
        private readonly int layoutLayer;
        private readonly bool legacy;
        internal FontPainter Painter { get; }
        private bool disposed;
        public float ScaleX = 1f;
        public float ScaleY = 1f;
        /// <summary>Reduces the advance between adjacent characters in logical pixels.</summary>
        public int AdvanceReduction { get; set; }
        /// <summary>Enables reuse of short shaped runs and retained paragraph layouts.</summary>
        public bool LayoutCachingEnabled { get; set; } = true;

        internal TrueTypeFont(float size, int stroke, FontStyleDefinition definition, FontCache data,
            Func<string, FontFace> readFace, FontFace[] defaultFaces = null,
            IReadOnlyDictionary<string, bool> features = null, IReadOnlyDictionary<string, int> featureValues = null,
            FontFallbackChain fallbacks = null, string language = null)
        {
            this.data = data ?? throw new ArgumentNullException(nameof(data));
            fontFeatures = FontFeatureSettings.Create(definition?.Features, features, definition?.FeatureValues, featureValues);
            legacy = definition == null;
            var definitions = (definition ?? new FontStyleDefinition()).Resolve(size);
            var resolver = new FontSourceResolver(readFace);
            layers = new FontLayer[definitions.Length];
            primarySources = new FontSource[definitions.Length][];
            enabledLayers = new bool[definitions.Length];
            layoutLayer = definitions.Length - 1;
            for (int i = 0; i < definitions.Length; i++)
            {
                var style = definitions[i];
                primarySources[i] = resolver.Resolve(style);
                var sources = new List<FontSource>(primarySources[i]);
                if (defaultFaces != null)
                    foreach (var fallback in defaultFaces)
                        if (!sources.Any(entry => entry.Face == fallback)) sources.Add(new(fallback, 1));
                layers[i] = BindLayer(style, sources, fallbacks, language);
                enabledLayers[i] = style.Enabled;
                if (definition?.LayoutLayer == style.Name) layoutLayer = i;
            }
            Ascent = layers[layoutLayer].Run.LogicalAscent;
            Height = layers[layoutLayer].Run.LogicalHeight;
            LineSpacingOffset = definition?.LineSpacingOffset ?? 0;
            Painter = new(this, data, layoutLayer, legacy, Math.Max(stroke, 0));
            data.SourcesInvalidated += OnSourcesInvalidated;
        }

        private FontLayer BindLayer(ResolvedFontLayer style, List<FontSource> sources,
            FontFallbackChain fallbacks = null, string language = null)
        {
            if (sources.Count == 0 && fallbacks != null) sources.Add(new(fallbacks.Get(0), 1f));
            if (sources.Count == 0) throw new InvalidDataException("No available font source for layer: " + style.Name);
            return new(style, data.GetRun(sources.Select(s => s.Face).ToArray(), style.Size * FontCache.Resolution,
                style.Spacing, legacy, sources.Select(s => s.Scale).ToArray(), language, fallbacks, fontFeatures));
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
            Action release = OnDisposed;
            OnDisposed = null;
            release?.Invoke();
        }

        internal int LayoutVersion { get; private set; }
        public override int MetricsVersion => HashCode.Combine(base.MetricsVersion, LayoutVersion, ScaleX, ScaleY, AdvanceReduction);
        internal void ClearLayoutCache()
        {
            ClearBlockCache();
            columns.Clear();
            LayoutVersion++;
        }

        internal bool CanCacheTextLayout(string text) => LayoutCachingEnabled && text.Length <= 4096;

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
                replacement[index] = BindLayer(style, new(primarySources[index]), fallbacks, language);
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

        internal int LayoutLayer => layoutLayer;
        internal bool[] EnabledLayers => enabledLayers;

        internal override PreparedTextRun PrepareRun(string text, bool? rightToLeft, float pen) => PrepareRun(text, rightToLeft, pen, default);

        internal PreparedTextRun PrepareRun(string text, bool? rightToLeft, float pen, TextFeatureSlice ranges)
        {
            EnsureActive();
            if (text == "\t") return base.PrepareRun(text, rightToLeft, pen);
            var layers = this.layers;
            var shapes = new ShapedLine[layers.Length];
            for (int i = 0; i < layers.Length; i++)
                shapes[i] = i > 0 && layers[i].Run == layers[i - 1].Run ? shapes[i - 1] : GetLayout(layers[i].Run, text, rightToLeft, ranges);
            return new GlyphRun(this, text, rightToLeft, shapes, layers, ScaleX, ScaleY);
        }

        internal override float RunSpacing => layers[layoutLayer].Run.Spacing * ScaleX;
        internal override float TabInterval => ScaleX > 0 ? Math.Max(0, layers[layoutLayer].Run.TabInterval * ScaleX - 4f * AdvanceReduction) : 0;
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

        private ShapedLine MeasureLayout(string text, bool? rightToLeft, TextFeatureSlice ranges)
        {
            var run = layers[layoutLayer].Run;
            return GetLayout(ranges.Empty ? run.ForMeasurement() : run, text, rightToLeft, ranges);
        }

        public float MeasureTextWidth(ReadOnlySpan<char> text) => MeasureTextWidth(text.ToString());
        internal override float MeasureRange(string text, int start, int end) => MeasureRun(text[start..end], null);

        public override int StringWidth(string text) => (int)Math.Ceiling(MeasureTextWidth(text));

        public int StringWidth(StringBuilder text) => StringWidth(text?.ToString());

        public override TextHitMap GetTextHitMap(string? line)
        {
            var rows = NaturalLayout(line).Lines;
            if (rows.Count == 0) return TextLayoutLine.EmptyMap;
            if (rows.Count == 1) return rows[0].HitMap;
            // The legacy one-dimensional map uses original offsets even for callers passing multiple lines.
            return new(rows.SelectMany(row => row.HitMap.Cells.Select(cell => cell with
                { Start = cell.Start + row.Start, End = cell.End + row.Start })));
        }

        protected internal override TextHitMap GetTextHitMap(string? line, bool? rightToLeft)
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

        public override int RuneWidth(PortableRune rune)
        {
            return (int)Math.Ceiling(RuneAdvance(rune, null));
        }

        public override int CharWidthKern(char current, char previous)
        {
            return char.IsSurrogate(current) ? 0 : RuneWidthKern(new Rune(current), previous);
        }

        public override int RuneWidthKern(PortableRune current, char previous)
        {
            return (int)Math.Ceiling(RuneAdvance(current, previous == '\0' || char.IsSurrogate(previous) ? null : new Rune(previous)));
        }

        public override float RuneAdvance(PortableRune current, PortableRune? previous)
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

        internal void EnsureActive()
        {
            BclCompat.ThrowIfDisposed(!IsValid, this);
        }

        private ShapedLine GetLayout(ShapingRun run, string text, bool? rightToLeft = null, TextFeatureSlice ranges = default) =>
            run.Shape(text, LineSpacingOffset, LayoutCachingEnabled, rightToLeft, ScaleX > 0 ? AdvanceReduction / ScaleX : 0, ranges);

        public override void DrawString(DrawingContext g, int x, int y, string text, Color color, FRect clip)
        {
            Painter.DrawText(g, x + g.TransX, y + g.TransY, text, color, clip, null, false);
        }

        /// <summary>Prepares the current layers' text layout and glyph atlas on the render thread.</summary>
        public void PrecacheText(string text)
        {
            BclCompat.ThrowIfNull(text);
            var lines = NaturalLayout(text).Lines;
            for (int row = 0; row < lines.Count; row++)
            {
                var fragments = lines[row].Fragments;
                for (int index = 0; index < fragments.Count; index++)
                    if (fragments[index].Prepared is GlyphRun run) Painter.PrecacheRun(run);
            }
        }

        public override void DrawStringF(DrawingContext g, float x, float y, string text, Color color, FRect clip)
        {
            Painter.DrawText(g, x + g.TransX, y + g.TransY, text, color, clip, null, false);
        }

        protected internal override void DrawRun(DrawingContext g, float x, float y, string text, Color color, FRect clip, bool? rightToLeft) =>
            Painter.DrawText(g, x + g.TransX, y + g.TransY, text, color, clip, null, false, rightToLeft: rightToLeft);

        public void DrawString(DrawingContext g, int x, int y, StringBuilder text, Color color)
        {
            Painter.DrawText(g, x + g.TransX, y + g.TransY, text?.ToString(), color, g.ClippingRectangle, null, false);
        }

        public void DrawStringWithoutEffects(DrawingContext g, int x, int y, string text, Color color, FRect clip)
        {
            Painter.DrawText(g, x + g.TransX, y + g.TransY, text, color, clip, null, true);
        }

        private readonly record struct ColumnKey(string Text, float Limit, int Count, VerticalColumnOrder Order,
            TextTrimming Trim, int Revision, TextFeatureSlice Features, DictionaryLineBreaks Breaks);
        private RecentLayouts<ColumnKey, VerticalTextLayout> columns;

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
            var dictionaryBreaks = DictionaryLineBreaks.Resolve(this, inheritedBreaks);
            ColumnKey key = new(text, maxHeight, maxColumns, order, trimming, MetricsVersion, features, dictionaryBreaks);
            bool cache = CanCacheTextLayout(text);
            if (cache && columns.Find(key) is { } previous) return previous;
            float limit = Math.Max(0, maxHeight / Math.Max(ScaleY, float.Epsilon));
            float reduction = ScaleY > 0 ? AdvanceReduction / ScaleY : 0;
            var bodyRun = layers[layoutLayer].Run;
            var body = bodyRun.Columns.Vertical(text, limit, LineSpacingOffset, maxColumns, order, trimming, cache, reduction, dictionaryBreaks, features);
            var shapes = new VerticalGlyphLayout[layers.Length];
            for (int i = 0; i < layers.Length; i++)
            {
                var run = layers[i].Run;
                shapes[i] = run == bodyRun ? body :
                    i > 0 && run == layers[i - 1].Run ? shapes[i - 1] : run.Columns.AlignVerticalLayer(text, body, reduction, features);
            }
            var result = new VerticalTextLayout(this, shapes, layers, layoutLayer, enabledLayers, new(ScaleX, ScaleY));
            if (cache) columns.Store(key, result);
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

        public void DrawVerticalString(DrawingContext g, string text, float x, float y, Color color, float maxHeight = float.PositiveInfinity,
            int maxColumns = int.MaxValue, VerticalColumnOrder order = VerticalColumnOrder.RightToLeft, TextTrimming trimming = TextTrimming.None)
        {
            EnsureActive();
            if (string.IsNullOrEmpty(text) || maxColumns <= 0 || g.ClippingRectangle.IsEmpty()) return;
            DrawVertical(g, LayoutVerticalText(text, maxHeight, maxColumns, order, trimming), x, y, color);
        }

        internal void DrawVertical(DrawingContext g, VerticalTextLayout prepared, float x, float y, Color color, float sx = 1, float sy = 1) =>
            Painter.DrawVertical(g, prepared, x, y, color, sx, sy);

        public override void DrawStringMatrix(DrawingContext g, Transform2D matrix, string text, Color color)
        {
            // 与原版 TodDrawStringMatrix（0x511E50）一致：矩阵作用于左侧基线，平移由调用方提供。
            Painter.DrawText(g, 0f, 0f, text, color, g.ClippingRectangle, matrix, false);
        }

        public void DrawStringLayer(DrawingContext g, int x, int y, string text, Color color, int layer)
        {
            Painter.DrawText(g, x + g.TransX, y + g.TransY, text, color, g.ClippingRectangle, null, false, layer);
        }

        public void DrawStringMatrixLayer(DrawingContext g, float x, float y, string text, Color color, int layer, Transform2D matrix)
        {
            Painter.DrawText(g, x, y, text, color, g.ClippingRectangle, matrix, false, layer);
        }

        public Rect GetRenderBounds(string text) => Painter.GetRenderBounds(NaturalLayout(text));

        /// <summary>Returns caller-owned line and size arrays with a shared, read-only positioned layout.</summary>
        public CachedStringInfo GetWordWrappedSubStrings(string? text, Rect rectangle)
        {
            EnsureActive();
            text ??= string.Empty;
            return new(LayoutText(text, rectangle.Width));
        }
    }
}
