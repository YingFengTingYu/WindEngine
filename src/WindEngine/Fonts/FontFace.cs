using WindEngine.Fonts.ColorGlyphs;
using WindEngine.Fonts.ColorGlyphs.Svg;
using WindEngine.Fonts.OpenType;
using WindEngine.Fonts.Rasterization;
using WindEngine.Resources;
using static StbTrueTypeSharp.StbTrueType;

namespace WindEngine.Fonts
{
    internal sealed unsafe class FontFace : IDisposable
    {
        private readonly stbtt_fontinfo info;
        private readonly NativeResidentBuffer buffer;
        private readonly bool ownsBuffer;
        private readonly NativeResidentBuffer cffInstance;
        private readonly TrueTypeCompositeOutlines trueTypeOutlines;
        private readonly bool cff2Outlines;
        private readonly int generation;
        private readonly int ascent;
        private readonly int height;
        internal OpenTypeTables Tables { get; }
        internal float EmHeight { get; }
        private readonly int unitsPerEm;
        private readonly OpenTypeCmap characterMap;
        private readonly int glyphCount;
        internal FontBitmapStrikes Bitmaps { get; }
        internal SvgGlyphTable Svg { get; }
        internal bool HasMonochromeStrikes => Bitmaps?.Embedded.Exists == true;
        internal bool HasBitmapStrikeMetrics => HasMonochromeStrikes || Bitmaps?.HasRawColor == true;
        internal bool HasVerticalBitmapStrikeMetrics => HasBitmapStrikeMetrics || Bitmaps?.HasVerticalPngMetrics == true;

        private volatile bool disposed;
        private readonly Dictionary<(int First, int Second, bool Vertical), int> kernings = new();
        internal object LifetimeOwner { get; }
        internal int ByteLength { get; }
        internal bool IsDisposed => this.disposed || this.generation != this.buffer.Generation;

        public FontFace(ReadOnlySpan<byte> bytes, int faceIndex = 0, float[] location = null, int paletteIndex = 0,
            TrueTypePhantomPoints[] phantoms = null, bool cff2Outlines = false)
            : this(CopyFont(bytes, faceIndex), 0, bytes.Length, true, faceIndex, location, paletteIndex, phantoms, cff2Outlines)
        {
        }

        internal FontFace(NativeResidentBuffer buffer, int offset, int length, int faceIndex = 0, int paletteIndex = 0)
            : this(buffer, offset, length, false, faceIndex, paletteIndex: paletteIndex)
        {
        }

        private FontFace(NativeResidentBuffer buffer, int offset, int length, bool ownsBuffer, int faceIndex, float[] location = null,
            int paletteIndex = 0, TrueTypePhantomPoints[] phantoms = null, bool cff2Outlines = false)
        {
            this.buffer = buffer;
            this.ownsBuffer = ownsBuffer;
            ByteLength = length;
            lock (buffer.SyncRoot)
            {
                LifetimeOwner = buffer.GenerationIdentity;
                this.generation = buffer.Generation;
                try
                {
                    ReadOnlySpan<byte> bytes = buffer.GetSpan().Slice(offset, length);
                    int faceOffset = SfntDirectory.ValidateFont(bytes, faceIndex);
                    Tables = new OpenTypeTables(buffer.Memory.Slice(offset, length), faceOffset, location, paletteIndex);
                    bool hasCff2 = !Tables["CFF2"].Empty;
                    this.cff2Outlines = hasCff2 || cff2Outlines;
                    characterMap = new(Tables["cmap"]);
                    glyphCount = Tables["maxp"].U16(4);
                    if (Tables["glyf"] is { Empty: false } glyf && Tables["loca"] is { Empty: false } loca)
                        trueTypeOutlines = new(glyf, loca, Tables["head"].I16(50) == 1, glyphCount,
                            (glyph, outline) => phantoms == null ? TrueTypePhantomPoints.Read(Tables, glyph, outline) : phantoms[glyph]);
                    unitsPerEm = Tables["head"].U16(18);
                    if (unitsPerEm == 0) throw new InvalidDataException("Font units per em must be positive.");
                    if (!Tables["SVG "].Empty) Svg = new SvgGlyphTable(Tables, unitsPerEm);
                    var hhea = Tables["hhea"];
                    ascent = hhea.I16(4);
                    int descent = hhea.I16(6);
                    height = ascent - descent + hhea.I16(8);
                    EmHeight = (float)(ascent - descent) / unitsPerEm;
                    if (!Tables["CBLC"].Empty && !Tables["CBDT"].Empty || !Tables["sbix"].Empty ||
                        !Tables["EBLC"].Empty && !Tables["EBDT"].Empty)
                        Bitmaps = new FontBitmapStrikes(Tables);
                    if (Bitmaps == null || !Tables["glyf"].Empty || !Tables["CFF "].Empty || hasCff2)
                    {
                        var rasterBuffer = buffer;
                        if (hasCff2)
                        {
                            var instance = FontVariations.DefaultCff2(Tables);
                            cffInstance = rasterBuffer = CopyFont(instance, 0);
                            offset = faceOffset = 0;
                        }
                        info = new stbtt_fontinfo { isDataCopy = false };
                        GC.SuppressFinalize(info);
                        if (stbtt_InitFont(info, rasterBuffer.GetPointer(offset), faceOffset) == 0)
                            throw new InvalidDataException("stb could not initialize the font.");
                    }
                }
                catch
                {
                    if (this.info != null)
                    {
                        this.info.data = null;
                    }

                    ((IDisposable)cffInstance)?.Dispose();
                    if (ownsBuffer)
                    {
                        ((IDisposable)buffer).Dispose();
                    }

                    throw;
                }
            }
        }

        private static NativeResidentBuffer CopyFont(ReadOnlySpan<byte> bytes, int faceIndex)
        {
            SfntDirectory.ValidateFont(bytes, faceIndex);
            NativeResidentBuffer result = new(bytes.Length);
            bytes.CopyTo(result.GetSpan());
            return result;
        }

        private void EnsureActive()
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            this.buffer.EnsureGeneration(this.generation);
        }

        public int FindGlyph(int codepoint)
        {
            lock (this.buffer.SyncRoot)
            {
                EnsureActive();
                int glyph = characterMap.Glyph(codepoint);
                return glyph < glyphCount ? glyph : 0;
            }
        }

        internal int FindVariationGlyph(int codepoint, int selector)
        {
            lock (buffer.SyncRoot)
            {
                EnsureActive();
                int glyph = characterMap.VariationGlyph(codepoint, selector);
                return glyph < glyphCount ? glyph : 0;
            }
        }

        internal int VerticalOrigin(int glyph)
        {
            lock (buffer.SyncRoot)
            {
                EnsureActive();
                if (Tables.VerticalOrigin(glyph) is int origin) return origin;
                var vertical = Tables["vmtx"];
                if (vertical.Empty || info == null) return ascent;
                int bearing = Tables.Bearing(glyph, true);
                int x0, y0, x1, y1;
                stbtt_GetGlyphBox(info, glyph, &x0, &y0, &x1, &y1);
                return y1 + bearing;
            }
        }

        internal float[] CaretStops(int glyph, int count, float origin, float scale, float ppem, float start, float end,
            bool vertical = false)
        {
            lock (buffer.SyncRoot)
            {
                EnsureActive();
                return Tables.CaretStops(glyph, count, origin, scale, ppem, start, end, vertical, trueTypeOutlines);
            }
        }

        public int GetAscent(float pixels)
        {
            lock (this.buffer.SyncRoot)
            {
                EnsureActive();
                int result = (int)(this.ascent * (pixels / unitsPerEm) + 0.5f);
                GC.KeepAlive(this);
                return result;
            }
        }

        public int GetHeight(float pixels)
        {
            lock (this.buffer.SyncRoot)
            {
                EnsureActive();
                int result = (int)(this.height * (pixels / unitsPerEm) + 0.5f);
                GC.KeepAlive(this);
                return result;
            }
        }

        internal bool HasOutline(int glyph)
        {
            lock (buffer.SyncRoot)
            {
                EnsureActive();
                int left, bottom, right, top;
                return info != null && stbtt_GetGlyphBox(info, glyph, &left, &bottom, &right, &top) != 0 && right > left && top > bottom;
            }
        }

        internal bool HasColor(int glyph, float pixels, bool vertical = false, float? bitmapPixels = null)
        {
            lock (buffer.SyncRoot)
            {
                EnsureActive();
                return !ColorGlyphPaint.Root(Tables["COLR"], glyph).Empty || Tables.ColorLayers(glyph).Any() ||
                    Bitmaps?.Find(glyph, pixels, bitmapPixels, vertical).Exists == true || Svg?.Find(glyph) != null;
            }
        }

        internal bool HasSvgGlyph(int glyph)
        {
            if (Svg == null) return false;
            lock (buffer.SyncRoot)
            {
                EnsureActive();
                return Svg.Find(glyph) != null;
            }
        }

        internal bool HasTextGlyph(int glyph, float pixels, bool vertical)
        {
            lock (buffer.SyncRoot)
            {
                EnsureActive();
                return HasOutline(glyph) || Bitmaps?.Embedded.Find(glyph, pixels, exact: false, vertical).Exists == true;
            }
        }

        internal BitmapLineMetrics GetBitmapLineMetrics(float pixels)
        {
            lock (buffer.SyncRoot)
            {
                EnsureActive();
                return Bitmaps?.Embedded.ScaledLineMetrics(pixels) ?? default;
            }
        }

        public GlyphMetrics GetMetrics(int glyph, float pixels, GlyphPresentation presentation = GlyphPresentation.Default,
            float? bitmapPixels = null, bool verticalBitmap = false)
        {
            lock (this.buffer.SyncRoot)
            {
                EnsureActive();
                // 字号表示 em 的像素大小；不能把它当作 ascent-descent 的目标高度。
                float scale = pixels / unitsPerEm;
                bool color = presentation == GlyphPresentation.Default;
                if (color && Svg?.Find(glyph) is { } svg) return svg.Metrics(this, glyph, pixels, scale);
                if (color && !Tables["CPAL"].Empty && ColorGlyphPaint.Root(Tables["COLR"], glyph) is { Empty: false } paint)
                    return ColorGlyphPaint.Metrics(this, pixels, glyph, scale, paint);
                if (Bitmaps != null)
                {
                    bool allowBitmap = presentation != GlyphPresentation.Outline;
                    var bitmap = color ? Bitmaps.Find(glyph, pixels, bitmapPixels, verticalBitmap) : default;
                    if (allowBitmap && !bitmap.Exists && HasMonochromeStrikes)
                        bitmap = Bitmaps.Embedded.Find(glyph, bitmapPixels ?? pixels, exact: HasOutline(glyph), vertical: verticalBitmap);
                    if (presentation == GlyphPresentation.Text && !bitmap.Exists && info == null)
                        bitmap = Bitmaps.Find(glyph, pixels, bitmapPixels, verticalBitmap);
                    if (bitmap.Exists || info == null)
                    {
                        float advancePixels = Tables.Advance(glyph) * scale;
                        if (!bitmap.Exists) return new(this, glyph, pixels, scale, advancePixels, 0, 0, 0, 0);
                        float sx = pixels / bitmap.PpemX, sy = pixels / bitmap.PpemY;
                        if (bitmap.StrikeAdvance is int strikeAdvance)
                            advancePixels = strikeAdvance * (bitmap.VerticalPlacement ? sy : sx);
                        float left = bitmap.Left * sx, top = bitmap.Top * sy;
                        if (bitmap.RelativeToOutline && info != null && !Tables["glyf"].Empty)
                        {
                            int minX, minY, maxX, maxY;
                            if (stbtt_GetGlyphBox(info, glyph, &minX, &minY, &maxX, &maxY) != 0)
                            {
                                left += minX * scale;
                                top -= minY * scale;
                            }
                        }
                        var (width, height) = bitmap.ScaledSize ?? (bitmap.Width, bitmap.Height);
                        return new(this, glyph, pixels, scale, advancePixels, (int)MathF.Round(left),
                            (int)MathF.Round(top), width == 0 ? 0 : Math.Max(1, (int)MathF.Round(width * sx)),
                            height == 0 ? 0 : Math.Max(1, (int)MathF.Round(height * sy)), bitmap);
                    }
                }
                int advance;
                int bearing;
                int x0;
                int y0;
                int x1;
                int y1;
                stbtt_GetGlyphHMetrics(this.info, glyph, &advance, &bearing);
                stbtt_GetGlyphBitmapBox(this.info, glyph, scale, scale, &x0, &y0, &x1, &y1);
                GC.KeepAlive(this);
                return new GlyphMetrics(this, glyph, pixels, scale, advance * scale, x0, y0, x1 - x0, y1 - y0);
            }
        }

        internal int GetLegacyKerning(int previous, int current, bool vertical = false)
        {
            lock (this.buffer.SyncRoot)
            {
                EnsureActive();
                var key = (previous, current, vertical);
                if (!this.kernings.TryGetValue(key, out int value))
                {
                    value = Tables.LegacyKerning(previous, current, vertical);
                    if (this.kernings.Count >= 4096)
                    {
                        this.kernings.Clear();
                    }

                    this.kernings.Add(key, value);
                }

                return value;
            }
        }

        public void Rasterize(in GlyphMetrics glyph, Span<byte> pixels, int width, int padding)
        {
            lock (this.buffer.SyncRoot)
            {
                EnsureActive();
                if (glyph.Width == 0 || glyph.Height == 0)
                {
                    return;
                }

                fixed (byte* target = pixels)
                {
                    byte* start = target + padding * width + padding;
                    if (trueTypeOutlines?.CompositeShape(glyph.GlyphId) is { } shape)
                    {
                        var bitmap = new stbtt__bitmap { pixels = start, w = glyph.Width, h = glyph.Height, stride = width };
                        fixed (stbtt_vertex* vertices = shape)
                            stbtt_Rasterize(&bitmap, .35f, vertices, shape.Length, glyph.Scale, glyph.Scale, 0, 0,
                                glyph.X, glyph.Y, 1, this.info.userdata, useOldRasterizer: false);
                    }
                    else if (cff2Outlines)
                    {
                        // CFF2 permits overlaps and requires nonzero winding. The default
                        // stb rasterizer counts overlapping areas more than once.
                        stbtt_vertex* vertices;
                        int count = stbtt_GetGlyphShape(info, glyph.GlyphId, &vertices);
                        try
                        {
                            var bitmap = new stbtt__bitmap { pixels = start, w = glyph.Width, h = glyph.Height, stride = width };
                            stbtt_Rasterize(&bitmap, .35f, vertices, count, glyph.Scale, glyph.Scale, 0, 0,
                                glyph.X, glyph.Y, 1, info.userdata, useOldRasterizer: true);
                        }
                        finally { stbtt_FreeShape(info, vertices); }
                    }
                    else stbtt_MakeGlyphBitmap(this.info, start, glyph.Width, glyph.Height, width, glyph.Scale, glyph.Scale, glyph.GlyphId);
                }

                GC.KeepAlive(this);
            }
        }

        public void PaintBitmap(in GlyphMetrics glyph, Span<byte> output, int padding, bool smoothing)
        {
            lock (buffer.SyncRoot)
            {
                EnsureActive();
                glyph.Bitmap.Paint(output, glyph.Width, glyph.Height, padding, smoothing);
            }
        }

        public void Dispose()
        {
            lock (this.buffer.SyncRoot)
            {
                if (this.disposed)
                {
                    return;
                }

                this.disposed = true;
                if (info != null) info.data = null;
                this.kernings.Clear();
                ((IDisposable)cffInstance)?.Dispose();
            }

            if (this.ownsBuffer)
            {
                ((IDisposable)this.buffer).Dispose();
            }
        }
    }
}
