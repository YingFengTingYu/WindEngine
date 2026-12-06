using System;
using System.Buffers;
using System.Text;

namespace WindEngine
{
    public abstract class Font : IDisposable
    {
        internal DictionaryLineBreaks DictionaryBreaks { get; set; }
        public int Ascent;
        public int AscentPadding;
        public int Height;
        public int LineSpacingOffset;
        protected Font()
        {
            this.Ascent = 0;
            this.Height = 0;
            this.AscentPadding = 0;
            this.LineSpacingOffset = 0;
        }

        public virtual void Dispose()
        {
        }

        public virtual int GetAscent()
        {
            return this.Ascent;
        }

        public virtual int GetAscentPadding()
        {
            return this.AscentPadding;
        }

        public virtual int GetDescent()
        {
            return this.Height - this.Ascent;
        }

        public virtual int GetHeight()
        {
            return this.Height;
        }

        public virtual int GetLineSpacingOffset()
        {
            return this.LineSpacingOffset;
        }

        public virtual int GetLineSpacing()
        {
            return this.Height + this.LineSpacingOffset;
        }

        /// <summary>Changes when layout or its captured drawing state needs to be rebuilt.</summary>
        /// <remarks>Mutable custom fonts should include their own layout and drawing revision.</remarks>
        public virtual int MetricsVersion => HashCode.Combine(Ascent, AscentPadding, Height, LineSpacingOffset, (int)ParagraphDirection, DictionaryBreaks);

        /// <summary>Default base direction for horizontal text drawn with this font.</summary>
        public TextParagraphDirection ParagraphDirection { get; set; }

        /// <summary>Captures the custom font used to draw a retained text run.</summary>
        /// <remarks>
        /// The default shallow copy captures field values. Override to capture mutable state held in
        /// shared objects or external resources. The returned font is used for drawing and is never
        /// disposed by the layout.
        /// </remarks>
        protected virtual Font CreateLayoutSnapshot() => (Font)MemberwiseClone();

        public virtual TextHitMap GetTextHitMap(string line) => TextHitMap.Simple(this, line ?? string.Empty);

        /// <summary>Returns source-indexed cells for a run in its resolved direction.</summary>
        protected internal virtual TextHitMap GetTextHitMap(string line, bool? rightToLeft) => GetTextHitMap(line);
        internal virtual float LayoutAscent => GetAscent();
        internal virtual float LayoutHeight => GetHeight();
        internal virtual float LayoutLineSpacing => GetLineSpacing();

        internal virtual PreparedTextRun PrepareRun(string text, bool? rightToLeft, float pen)
        {
            float width = MeasureVisualRun(text, rightToLeft, pen);
            var map = text == "\t" ? new TextHitMap([new(0, 1, 0, width, rightToLeft == true)]) : GetTextHitMap(text, rightToLeft);
            return new(this, text, rightToLeft, width, map, text == "\t" ? null : CreateLayoutSnapshot());
        }

        internal virtual float RunSpacing => 0;
        internal static float TabAdvance(float pen, float interval) =>
            interval > 0 ? (MathF.Floor(pen / interval) + 1) * interval - pen : 0;
        internal virtual float TabInterval => 4 * CharWidth(' ');
        internal float MeasureVisualRun(string text, bool? rightToLeft, float pen) =>
            text == "\t" ? TabAdvance(pen, TabInterval) : MeasureRun(text, rightToLeft);
        /// <summary>Measures a resolved run. A null direction allows the font to use the natural order.</summary>
        protected internal virtual float MeasureRun(string text, bool? rightToLeft) => MeasureRange(text, 0, text.Length);
        /// <summary>Paints the run at its baseline using the same direction as measurement.</summary>
        protected internal virtual void DrawRun(Graphics g, float x, float y, string text, Color color, FRect clip, bool? rightToLeft) =>
            DrawStringF(g, x, y, text, color, clip);
        /// <summary>Paints a transformed run, retaining the resolved direction.</summary>
        protected internal virtual void DrawRunMatrix(Graphics g, Transform2D matrix, string text, Color color, bool? rightToLeft) =>
            DrawStringMatrix(g, matrix, text, color);

        public TextLayout LayoutText(string text, float width = float.PositiveInfinity, bool wrap = true, int maxLines = int.MaxValue,
            TextAlignment alignment = TextAlignment.Left, TextTrimming trimming = TextTrimming.None, float? lineSpacing = null)
        {
            return LayoutBlock(text, width, wrap, maxLines, alignment, trimming, lineSpacing ?? LayoutLineSpacing);
        }

        /// <summary>Lays out a paragraph with an explicit base direction without modifying the font.</summary>
        public TextLayout LayoutText(TextParagraphDirection paragraphDirection, string text, float width = float.PositiveInfinity,
            bool wrap = true, int maxLines = int.MaxValue, TextAlignment alignment = TextAlignment.Left,
            TextTrimming trimming = TextTrimming.None, float? lineSpacing = null) =>
            LayoutBlock(text, width, wrap, maxLines, alignment, trimming, lineSpacing ?? LayoutLineSpacing, direction: paragraphDirection);

        private readonly record struct BlockKey(string Text, float Width, bool Wrap, int MaxLines,
            TextAlignment Alignment, TextTrimming Trimming, float Spacing, int Indent, int Limit,
            float Ascent, float Height, int Revision, DictionaryLineBreaks Dictionaries, TextParagraphDirection Direction, TextFeatureSlice Features);
        private sealed record CachedBlock(BlockKey Key, TextLayout Layout);
        private volatile CachedBlock lastBlock;
        internal void ClearBlockCache() => lastBlock = null;

        private BlockKey MakeBlockKey(string text, float width, bool wrap, int maxLines, TextAlignment alignment,
            TextTrimming trimming, float spacing, int firstIndent, int visibleLimit, DictionaryLineBreaks dictionaries, TextParagraphDirection direction, TextFeatureSlice features = default) =>
            new(text, width, wrap, maxLines, alignment, trimming, spacing, firstIndent, visibleLimit,
                LayoutAscent, LayoutHeight, MetricsVersion, dictionaries, direction, features);

        internal TextLayout FindCachedNaturalLayout(string text)
        {
            if (lastBlock is not { } previous || this is not TrueTypeFont { StringWidthCachingEnabled: true }) return null;
            var key = MakeBlockKey(text, float.PositiveInfinity, false, int.MaxValue, TextAlignment.Left, TextTrimming.None,
                LayoutLineSpacing, 0, int.MaxValue, DictionaryBreaks ?? DictionaryLineBreaks.Standalone, ParagraphDirection);
            return previous.Key == key ? previous.Layout : null;
        }

        internal TextLayout LayoutBlock(string text, float width, bool wrap, int maxLines, TextAlignment alignment,
            TextTrimming trimming, float spacing, int firstIndent = 0, int visibleLimit = int.MaxValue,
            DictionaryLineBreaks dictionaryBreaks = null, TextParagraphDirection? direction = null, TextFeatureSlice features = default)
        {
            text ??= string.Empty;
            wrap &= float.IsFinite(width);
            if (visibleLimit >= text.Length) visibleLimit = int.MaxValue;
            dictionaryBreaks = DictionaryBreaks ?? dictionaryBreaks ?? DictionaryLineBreaks.Standalone;
            bool cache = this is TrueTypeFont trueType && trueType.CanCacheTextLayout(text);
            var key = MakeBlockKey(text, width, wrap, maxLines, alignment, trimming, spacing, firstIndent, visibleLimit, dictionaryBreaks, direction ?? ParagraphDirection, features);
            if (cache && lastBlock is { } previous && previous.Key == key) return previous.Layout;
            var layout = TextLineBreaker.Layout(this, text, width, wrap, maxLines, alignment, trimming, spacing,
                dictionaryBreaks: dictionaryBreaks, firstIndent: firstIndent, visibleLimit: visibleLimit, direction: key.Direction, features: features);
            if (cache) lastBlock = new(key, layout);
            return layout;
        }

        internal virtual float MeasureRange(string text, int start, int end) => StringWidth(text[start..end]);

        public virtual int StringWidth(string @string)
        {
            return 0;
        }

        public virtual int CharWidth(char @char)
        {
            return StringWidth(@char.ToString());
        }

        public static Rune DecodeRune(ReadOnlySpan<char> text, out int charsConsumed)
        {
            OperationStatus status = Rune.DecodeFromUtf16(text, out Rune aRune, out charsConsumed);
            if (status == OperationStatus.Done)
            {
                return aRune;
            }

            charsConsumed = 1;
            return Rune.ReplacementChar;
        }

        internal static bool IsBidiControl(int scalar) => scalar is 0x061c or 0x200e or 0x200f
            or >= 0x202a and <= 0x202e or >= 0x2066 and <= 0x2069;

        public virtual int RuneWidth(Rune rune)
        {
            return rune.IsBmp ? CharWidth((char)rune.Value) : StringWidth(rune.ToString());
        }

        public virtual int CharWidthKern(char @char, char prevChar)
        {
            return CharWidth(@char);
        }

        public virtual int RuneWidthKern(Rune rune, char prevChar)
        {
            return rune.IsBmp ? CharWidthKern((char)rune.Value, prevChar) : RuneWidth(rune);
        }

        public virtual float RuneAdvance(Rune rune, Rune? previousRune)
        {
            return RuneWidthKern(rune, previousRune is { IsBmp: true } previous ? (char)previous.Value : '\0');
        }

        public virtual void DrawString(Graphics g, int x, int y, string @string, Color color, FRect clipRect)
        {
        }

        public virtual void DrawStringF(Graphics g, float x, float y, string @string, Color color, FRect clipRect)
        {
            DrawString(g, (int)x, (int)y, @string, color, clipRect);
        }

        public virtual void DrawStringMatrix(Graphics g, Transform2D matrix, string @string, Color color)
        {
            // 基类只提供平移回退；完整矩阵由具体字体实现，均不重复应用 Graphics 平移。
            Graphics matrixGraphics = Graphics.GetNew(g);
            matrixGraphics.TransX = 0f;
            matrixGraphics.TransY = 0f;
            DrawStringF(matrixGraphics, matrix.M02, matrix.M12, @string, color, matrixGraphics.ClippingRectangle);
            matrixGraphics.PrepareForReuse();
        }

        public virtual Font AsImageFont()
        {
            return null;
        }
    }
}
