using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WindEngine.Resources;
using WindEngine.Textures;
using static StbTrueTypeSharp.StbTrueType;

namespace WindEngine
{
    internal enum GlyphPresentation { Default, Text, Outline }

    internal readonly record struct StbFontSource(StbFontFace Face, float Scale);
    internal sealed unsafe class StbFontFace : IDisposable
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

        private bool disposed;
        private readonly Dictionary<(int First, int Second, bool Vertical), int> kernings = new();
        internal NativeResidentBuffer ResidentOwner => this.ownsBuffer ? null : this.buffer;
        internal object LifetimeOwner => this.buffer;
        internal int ByteLength { get; }
        internal bool IsDisposed => this.disposed || this.generation != this.buffer.Generation;

        public StbFontFace(ReadOnlySpan<byte> bytes, int faceIndex = 0, float[] location = null, int paletteIndex = 0,
            TrueTypePhantomPoints[] phantoms = null, bool cff2Outlines = false)
            : this(CopyFont(bytes, faceIndex), 0, bytes.Length, true, faceIndex, location, paletteIndex, phantoms, cff2Outlines)
        {
        }

        internal StbFontFace(NativeResidentBuffer buffer, int offset, int length, int faceIndex = 0, int paletteIndex = 0)
            : this(buffer, offset, length, false, faceIndex, paletteIndex: paletteIndex)
        {
        }

        private StbFontFace(NativeResidentBuffer buffer, int offset, int length, bool ownsBuffer, int faceIndex, float[] location = null,
            int paletteIndex = 0, TrueTypePhantomPoints[] phantoms = null, bool cff2Outlines = false)
        {
            this.buffer = buffer;
            this.ownsBuffer = ownsBuffer;
            ByteLength = length;
            lock (buffer.SyncRoot)
            {
                this.generation = buffer.Generation;
                try
                {
                    ReadOnlySpan<byte> bytes = buffer.GetSpan().Slice(offset, length);
                    int faceOffset = ValidateFont(bytes, faceIndex);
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
            ValidateFont(bytes, faceIndex);
            NativeResidentBuffer result = new(bytes.Length);
            bytes.CopyTo(result.GetSpan());
            return result;
        }

        internal static int ValidateFont(ReadOnlySpan<byte> bytes, int faceIndex)
        {
            // 在调用指针接口前检查 SFNT 的表目录与文件范围。
            if (bytes.Length < 12 || bytes.Length > 64 * 1024 * 1024)
            {
                throw new InvalidDataException("Invalid font file size.");
            }

            int faceOffset = 0;
            uint signature = BinaryPrimitives.ReadUInt32BigEndian(bytes);
            if (signature == 0x74746366)
            {
                uint faceCount = BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]);
                if (faceCount == 0 || faceCount > 256 || 12UL + faceCount * 4UL > (ulong)bytes.Length)
                {
                    throw new InvalidDataException("Invalid TTC face directory.");
                }

                if ((uint)faceIndex >= faceCount)
                {
                    throw new ArgumentOutOfRangeException(nameof(faceIndex));
                }

                uint offset = BinaryPrimitives.ReadUInt32BigEndian(bytes[(12 + faceIndex * 4)..]);
                if ((ulong)offset + 12 > (ulong)bytes.Length)
                {
                    throw new InvalidDataException("Invalid TTC face offset.");
                }

                faceOffset = (int)offset;
                signature = BinaryPrimitives.ReadUInt32BigEndian(bytes[faceOffset..]);
            }
            else if (faceIndex != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(faceIndex));
            }

            if (signature != 0x00010000 && signature != 0x4F54544F && signature != 0x74727565)
            {
                throw new InvalidDataException("Expected an SFNT TrueType/OpenType font.");
            }

            int count = BinaryPrimitives.ReadUInt16BigEndian(bytes[(faceOffset + 4)..]);
            if (count == 0 || faceOffset + 12 + count * 16 > bytes.Length)
            {
                throw new InvalidDataException("Invalid font table directory.");
            }

            for (int i = 0; i < count; i++)
            {
                ReadOnlySpan<byte> entry = bytes.Slice(faceOffset + 12 + i * 16, 16);
                uint offset = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
                uint length = BinaryPrimitives.ReadUInt32BigEndian(entry[12..]);
                if ((ulong)offset + length > (ulong)bytes.Length)
                {
                    throw new InvalidDataException("Font table is outside the file.");
                }
            }

            return faceOffset;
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
            if (Tables.VerticalOrigin(glyph) is int origin) return origin;
            var vertical = Tables["vmtx"];
            if (vertical.Empty || info == null) return ascent;
            int bearing = Tables.Bearing(glyph, true);
            lock (buffer.SyncRoot)
            {
                EnsureActive();
                int x0, y0, x1, y1;
                stbtt_GetGlyphBox(info, glyph, &x0, &y0, &x1, &y1);
                return y1 + bearing;
            }
        }

        internal float[] CaretStops(int glyph, int count, float origin, float scale, float ppem, float start, float end,
            bool vertical = false) =>
            Tables.CaretStops(glyph, count, origin, scale, ppem, start, end, vertical, trueTypeOutlines);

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

        public StbGlyphMetrics GetMetrics(int glyph, float pixels, GlyphPresentation presentation = GlyphPresentation.Default,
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
                return new StbGlyphMetrics(this, glyph, pixels, scale, advance * scale, x0, y0, x1 - x0, y1 - y0);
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

        public void Rasterize(in StbGlyphMetrics glyph, Span<byte> pixels, int width, int padding)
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

        public void PaintBitmap(in StbGlyphMetrics glyph, Span<byte> output, int padding, bool smoothing)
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

    internal readonly record struct StbGlyphMetrics(StbFontFace Face, int GlyphId, float Pixels, float Scale, float Advance, int X, int Y, int Width, int Height, FontBitmap Bitmap = default, IFontGlyphPaint Paint = null)
    {
        internal bool HasColor => Bitmap.HasColor || Paint != null;
        internal float BitmapPixels { get; init; }
        internal GlyphPresentation Presentation { get; init; }
        internal bool VerticalBitmap { get; init; }

        // The two bearings locate the same pixel from different origins.
        internal (float X, float Y)? BitmapVerticalOrigin => Bitmap.HorizontalBearing is { } bearing
            ? ((MathF.Round(bearing.Left * (Pixels / Bitmap.PpemX)) - X) / Scale,
                (Y - MathF.Round(bearing.Top * (Pixels / Bitmap.PpemY))) / Scale)
            : null;
    }
    internal sealed class StbFontData : IDisposable
    {
        private readonly RenderContext renderContext;
        private readonly int paletteIndex;
        public StbFontData(RenderContext context, int paletteIndex = 0)
        {
            renderContext = context ?? throw new ArgumentNullException(nameof(context));
            this.paletteIndex = paletteIndex;
        }
        public const float Resolution = 2f;
        private const int AtlasSize = 1024;
        internal int AtlasWidthLimit => Math.Min(4096, (renderContext.GraphicsDriver as IAssetTextureDriver)?.MaxAssetTextureWidth ?? 4096);
        internal int AtlasHeightLimit => Math.Min(4096, (renderContext.GraphicsDriver as IAssetTextureDriver)?.MaxAssetTextureHeight ?? 4096);
        private static long atlasClock;
        private int writingAtlas;
        internal long AtlasBytes { get { lock (SyncRoot) return atlases.Sum(page => page.Bytes); } }
        internal long OldestAtlas
        {
            get
            {
                lock (SyncRoot)
                {
                    long min = long.MaxValue;
                    if (writingAtlas == 0) foreach (var page in atlases) min = Math.Min(min, page.Use.Stamp);
                    return min;
                }
            }
        }
        internal bool RetireAtlas(long stamp)
        {
            GlyphAtlas page;
            lock (SyncRoot)
            {
                if (writingAtlas != 0) return false;
                page = atlases.Find(a => a.Use.Stamp == stamp);
                if (page == null) return false;
                atlases.Remove(page);
                foreach (var key in glyphs.Where(p => p.Value.Image == page.Image).Select(p => p.Key).ToArray())
                    glyphs.Remove(key);
            }
            page.Image.Dispose();
            return true;
        }
        private bool disposed;
        private readonly Dictionary<FontSourceKey, StbFontFace> faces = new(16);
        private readonly Dictionary<string, StbFontFace> sourcePaths = new(StringComparer.Ordinal);
        private readonly Dictionary<(StbFontFace Face, int Glyph, float Pixels, GlyphPresentation Presentation, float BitmapPixels, bool VerticalBitmap), int> metricIndices = new(512);
        private readonly Dictionary<int, StbGlyphMetrics> metrics = new(512);
        private int nextMetricIndex;
        private readonly HashSet<NativeResidentBuffer> residentSources = new();
        internal event Action SourcesInvalidated;
        private readonly Dictionary<(int Index, int Radius, bool Smoothing, bool BlackOutline, float Inset, bool IntrinsicColor, Color Foreground), StbCachedGlyph> glyphs = new(512);
        private readonly List<GlyphAtlas> atlases = new(4);
        private readonly List<StbFontRun> runs = new(32);
        internal object SyncRoot { get; } = new();
        public bool IsDisposed => this.disposed;
        public int FaceCount => this.faces.Count;
        public int RunCount => this.runs.Count;
        public int GlyphCount => this.glyphs.Count;

        public int LayoutCount
        {
            get
            {
                int count = 0;
                foreach (StbFontRun run in this.runs)
                {
                    count += run.LayoutCount;
                }

                return count;
            }
        }

        public long FontByteCount { get; private set; }

        public bool TryGetSource(string path, out StbFontFace face)
        {
            lock (SyncRoot)
            {
                ObjectDisposedException.ThrowIf(this.disposed, this);
                return this.sourcePaths.TryGetValue(path, out face);
            }
        }

        public void RegisterSource(string path, StbFontFace face)
        {
            lock (SyncRoot)
            {
                ObjectDisposedException.ThrowIf(this.disposed, this);
                this.sourcePaths[path] = face;
            }
        }

        public StbFontFace LoadFace(ReadOnlySpan<byte> bytes, int faceIndex = 0, float[] location = null,
            TrueTypePhantomPoints[] phantoms = null, bool cff2Outlines = false)
        {
            lock (SyncRoot)
            {
                ObjectDisposedException.ThrowIf(this.disposed, this);
                Span<byte> hash = stackalloc byte[32];
                SHA256.HashData(bytes, hash);
                FontContentKey key = new(bytes.Length, BinaryPrimitives.ReadUInt64LittleEndian(hash), BinaryPrimitives.ReadUInt64LittleEndian(hash[8..]), BinaryPrimitives.ReadUInt64LittleEndian(hash[16..]), BinaryPrimitives.ReadUInt64LittleEndian(hash[24..]));
                string anchors = phantoms == null ? null : Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(phantoms.AsSpan())));
                FontSourceKey sourceKey = new(key, null, faceIndex,
                    location == null ? null : Convert.ToHexString(MemoryMarshal.AsBytes(location.AsSpan())), anchors, cff2Outlines);
                if (!this.faces.TryGetValue(sourceKey, out StbFontFace face))
                {
                    face = new StbFontFace(bytes, faceIndex, location, paletteIndex, phantoms, cff2Outlines);
                    this.faces.Add(sourceKey, face);
                    FontByteCount += bytes.Length;
                }

                return face;
            }
        }

        public StbFontFace LoadResidentFace(ReadOnlyMemory<byte> memory, int faceIndex = 0)
        {
            if (!NativeResidentBuffer.TryGetOwner(memory, out NativeResidentBuffer owner, out int start, out int length, out int generation))
            {
                return LoadFace(memory.Span, faceIndex);
            }

            lock (SyncRoot)
            {
                ObjectDisposedException.ThrowIf(this.disposed, this);
                lock (owner.SyncRoot)
                {
                    owner.EnsureGeneration(generation);
                    ReadOnlySpan<byte> bytes = memory.Span;
                    Span<byte> hash = stackalloc byte[32];
                    SHA256.HashData(bytes, hash);
                    FontContentKey content = new(length, BinaryPrimitives.ReadUInt64LittleEndian(hash), BinaryPrimitives.ReadUInt64LittleEndian(hash[8..]), BinaryPrimitives.ReadUInt64LittleEndian(hash[16..]), BinaryPrimitives.ReadUInt64LittleEndian(hash[24..]));
                    FontSourceKey key = new(content, owner, faceIndex);
                    if (!this.faces.TryGetValue(key, out StbFontFace face))
                    {
                        face = new StbFontFace(owner, start, length, faceIndex, paletteIndex);
                        this.faces.Add(key, face);
                        if (!this.faces.Keys.Any(existing => existing != key && existing.Content == content && existing.Owner == owner))
                        {
                            FontByteCount += length;
                        }

                        if (this.residentSources.Add(owner))
                        {
                            owner.Invalidated += InvalidateResidentSource;
                        }
                    }

                    return face;
                }
            }
        }

        private void InvalidateResidentSource(NativeResidentBuffer owner)
        {
            List<GlyphAtlas> retiredAtlases = new();
            lock (SyncRoot)
            {
                owner.Invalidated -= InvalidateResidentSource;
                this.residentSources.Remove(owner);
                HashSet<StbFontFace> retiredFaces = new();
                foreach (KeyValuePair<FontSourceKey, StbFontFace> entry in this.faces.ToArray())
                {
                    if (entry.Key.Owner == owner)
                    {
                        retiredFaces.Add(entry.Value);
                        entry.Value.Dispose();
                        this.faces.Remove(entry.Key);
                        if (!this.faces.Keys.Any(existing => existing.Content == entry.Key.Content && existing.Owner == owner))
                        {
                            FontByteCount -= entry.Value.ByteLength;
                        }
                    }
                }

                foreach (KeyValuePair<string, StbFontFace> entry in this.sourcePaths.ToArray())
                {
                    if (retiredFaces.Contains(entry.Value))
                    {
                        this.sourcePaths.Remove(entry.Key);
                    }
                }

                foreach (StbFontRun run in this.runs.ToArray())
                {
                    if (run.UsesAny(retiredFaces))
                    {
                        run.Invalidate();
                        this.runs.Remove(run);
                    }
                }

                HashSet<int> retiredMetrics = new();
                foreach (var entry in this.metricIndices.ToArray())
                {
                    if (retiredFaces.Contains(entry.Key.Face))
                    {
                        retiredMetrics.Add(entry.Value);
                        this.metrics.Remove(entry.Value);
                        this.metricIndices.Remove(entry.Key);
                    }
                }

                foreach (var key in this.glyphs.Keys.ToArray())
                {
                    if (retiredMetrics.Contains(key.Index))
                    {
                        this.glyphs.Remove(key);
                    }
                }

                foreach (GlyphAtlas atlas in this.atlases.ToArray())
                {
                    if (atlas.LifetimeOwner == owner)
                    {
                        retiredAtlases.Add(atlas);
                        this.atlases.Remove(atlas);
                    }
                }
            }

            // 清理字体视图和资源引用，随后才能回收 Pool 的原始字节。
            SourcesInvalidated?.Invoke();
            foreach (GlyphAtlas atlas in retiredAtlases)
            {
                atlas.Image.Dispose();
            }
        }

        public int GetMetricIndex(StbFontFace face, int glyph, float pixels, GlyphPresentation presentation = GlyphPresentation.Default,
            float? bitmapPixels = null, bool verticalBitmap = false)
        {
            lock (SyncRoot)
            {
                ObjectDisposedException.ThrowIf(this.disposed, this);
                // The cache renders at twice the requested size, but strike choice
                // belongs to the logical text run and stays fixed when drawing it zoomed.
                verticalBitmap &= face.HasVerticalBitmapStrikeMetrics;
                float strikeSize = verticalBitmap || face.HasBitmapStrikeMetrics ? bitmapPixels ?? pixels / Resolution : 0;
                var key = (face, glyph, pixels, presentation, strikeSize, verticalBitmap);
                if (!this.metricIndices.TryGetValue(key, out int result))
                {
                    result = checked(this.nextMetricIndex++);
                    this.metrics.Add(result, face.GetMetrics(glyph, pixels, presentation, strikeSize, verticalBitmap) with
                    {
                        BitmapPixels = strikeSize, Presentation = presentation, VerticalBitmap = verticalBitmap
                    });
                    this.metricIndices.Add(key, result);
                }

                return result;
            }
        }

        public StbGlyphMetrics GetMetrics(int index)
        {
            lock (SyncRoot)
            {
                ObjectDisposedException.ThrowIf(this.disposed, this);
                ObjectDisposedException.ThrowIf(!this.metrics.TryGetValue(index, out StbGlyphMetrics value) || value.Face.IsDisposed, this);
                return value;
            }
        }

        public StbFontRun GetRun(ReadOnlySpan<StbFontFace> runFaces, float pixels, float spacing, bool legacy, ReadOnlySpan<float> sourceScales = default, string language = null, FontFallbackChain fallbacks = null, FontFeatureSettings features = null)
        {
            lock (SyncRoot)
            {
                ObjectDisposedException.ThrowIf(this.disposed, this);
                foreach (StbFontRun run in this.runs)
                {
                    if (run.Language == language && run.Fallbacks == fallbacks && FontFeatureSettings.Match(run.Features, features) && run.Matches(runFaces, pixels, spacing, legacy, sourceScales))
                    {
                        return run;
                    }
                }

                StbFontRun created = new(this, runFaces.ToArray(), pixels, spacing, legacy, sourceScales.ToArray(), language, fallbacks, features);
                this.runs.Add(created);
                return created;
            }
        }

        public StbCachedGlyph GetGlyph(int index, int radius, bool smoothing, bool blackOutline, float inset = 0f, bool intrinsicColor = true, Color foreground = default)
        {
            Interlocked.Increment(ref writingAtlas);
            try { return GetOrCreateGlyph(index, radius, smoothing, blackOutline, inset, intrinsicColor, foreground); }
            finally { Interlocked.Decrement(ref writingAtlas); }
        }

        private StbCachedGlyph GetOrCreateGlyph(int index, int radius, bool smoothing, bool blackOutline, float inset, bool intrinsicColor, Color foreground)
        {
            (int, int, bool, bool, float, bool, Color) key;
            StbCachedGlyph cached;
            StbGlyphMetrics glyph;
            lock (SyncRoot)
            {
                glyph = GetMetrics(index);
                key = (index, radius, smoothing, blackOutline, inset, glyph.HasColor && intrinsicColor,
                    glyph.Paint?.UsesForeground == true && intrinsicColor ? new Color(foreground.Red, foreground.Green, foreground.Blue) : default);
                if (this.glyphs.TryGetValue(key, out cached))
                {
                    cached.AtlasUse.Stamp = Interlocked.Increment(ref atlasClock);
                    return cached;
                }
            }

            int insetPadding = GetInsetPadding(inset);
            int padding = radius + insetPadding;
            int width = glyph.Width + padding * 2;
            int height = glyph.Height + padding * 2;
            if (width + 2 > AtlasWidthLimit || height + 2 > AtlasHeightLimit)
            {
                throw new InvalidDataException($"Font glyph exceeds the {AtlasWidthLimit}x{AtlasHeightLimit} atlas limit.");
            }

            byte[] pixels = ArrayPool<byte>.Shared.Rent(checked(width * height * 4));
            try
            {
                Span<byte> output = pixels.AsSpan(0, width * height * 4);
                lock (SyncRoot)
                {
                    ObjectDisposedException.ThrowIf(this.disposed, this);
                    RasterizeGlyph(glyph, radius, smoothing, blackOutline, output, insetPadding, intrinsicColor, foreground);
                }

                if (inset > 0f)
                {
                    FontInset.RasterizeRim(output, width, height, inset * Resolution);
                }

                GlyphAtlas atlas = null;
                Rect? area = null;
                lock (SyncRoot)
                {
                    ObjectDisposedException.ThrowIf(this.disposed || glyph.Face.IsDisposed, this);
                    foreach (GlyphAtlas candidate in this.atlases)
                    {
                        if (candidate.LifetimeOwner != glyph.Face.LifetimeOwner)
                        {
                            continue;
                        }

                        area = candidate.TryPack(width + 2, height + 2);
                        if (area.HasValue)
                        {
                            atlas = candidate;
                            break;
                        }
                    }
                }

                if (atlas == null)
                {
                    // 驱动可能切换到绘制线程；创建和上传纹理时不能持有 CPU 缓存锁。
                    GlyphAtlas created = new(this.renderContext, glyph.Face.LifetimeOwner,
                        Math.Max(Math.Min(AtlasWidthLimit, AtlasSize), width + 2), Math.Max(Math.Min(AtlasHeightLimit, AtlasSize), height + 2));
                    lock (SyncRoot)
                    {
                        if (!this.disposed && !glyph.Face.IsDisposed)
                        {
                            atlas = created;
                            this.atlases.Add(atlas);
                            area = atlas.TryPack(width + 2, height + 2);
                        }
                    }

                    if (atlas == null)
                    {
                        created.Image.Dispose();
                        throw new ObjectDisposedException(nameof(StbFontFace));
                    }
                }

                Rect destination = new(area.Value.X + 1, area.Value.Y + 1, width, height);
                this.renderContext.GraphicsDriver.SetImageData(atlas.Image, destination, pixels);
                lock (SyncRoot)
                {
                    ObjectDisposedException.ThrowIf(this.disposed || glyph.Face.IsDisposed, this);
                    if (!this.glyphs.TryGetValue(key, out cached))
                    {
                        cached = new StbCachedGlyph(atlas.Image, destination, glyph.X - padding, glyph.Y - padding, atlas.Use);
                        this.glyphs.Add(key, cached);
                    }

                    cached.AtlasUse.Stamp = Interlocked.Increment(ref atlasClock);
                    return cached;
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(pixels);
            }
        }

        internal static int GetInsetPadding(float inset)
        {
            return inset > 0f ? (int)MathF.Ceiling(inset * Resolution + 1.5f) : 0;
        }

        internal static void RasterizeGlyph(in StbGlyphMetrics glyph, int radius, bool smoothing, bool blackOutline, Span<byte> output, int insetPadding = 0, bool intrinsicColor = true, Color foreground = default)
        {
            int padding = radius + insetPadding;
            int width = glyph.Width + padding * 2;
            int height = glyph.Height + padding * 2;
            bool painted = glyph.Bitmap.Exists || glyph.Paint != null;
            if (painted)
            {
                if (glyph.Paint != null) glyph.Paint.Render(glyph, output, padding, foreground);
                else glyph.Face.PaintBitmap(glyph, output, padding, smoothing);
                if ((intrinsicColor || !glyph.HasColor) && radius == 0 && insetPadding == 0) return;
            }
            byte[] alphaBuffer = ArrayPool<byte>.Shared.Rent(checked(width * height));
            try
            {
                Span<byte> alpha = alphaBuffer.AsSpan(0, width * height);
                if (painted)
                {
                    for (int i = 0; i < alpha.Length; i++) alpha[i] = output[4 * i + 3];
                }
                else
                {
                    alpha.Clear();
                    glyph.Face.Rasterize(glyph, alpha, width, padding);
                }
                int radiusSquared = radius * radius;
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int fill = alpha[y * width + x];
                        int expanded = fill;
                        for (int dy = -radius; dy <= radius && expanded < 255; dy++)
                        {
                            int sourceY = y + dy;
                            if (sourceY < 0 || sourceY >= height)
                            {
                                continue;
                            }

                            for (int dx = -radius; dx <= radius && expanded < 255; dx++)
                            {
                                int sourceX = x + dx;
                                if (sourceX >= 0 && sourceX < width && dx * dx + dy * dy <= radiusSquared)
                                {
                                    expanded = Math.Max(expanded, alpha[sourceY * width + sourceX]);
                                }
                            }
                        }

                        int opacity = blackOutline ? fill + ((255 - fill) * expanded + 127) / 255 : expanded;
                        int color = blackOutline ? fill : opacity;
                        if (!smoothing && !(glyph.HasColor && intrinsicColor) && !glyph.Bitmap.StrikeAdvance.HasValue)
                        {
                            opacity = opacity >= 128 ? 255 : 0;
                            color = blackOutline ? (fill >= 128 ? 255 : 0) : opacity;
                        }

                        int index = (y * width + x) * 4;
                        if (!glyph.HasColor || !intrinsicColor)
                            output[index] = output[index + 1] = output[index + 2] = (byte)color;
                        output[index + 3] = (byte)opacity;
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(alphaBuffer);
            }
        }

        public void Dispose()
        {
            lock (SyncRoot)
            {
                if (this.disposed)
                {
                    return;
                }

                this.disposed = true;
                foreach (NativeResidentBuffer owner in this.residentSources)
                {
                    owner.Invalidated -= InvalidateResidentSource;
                }

                this.residentSources.Clear();
            }

            SourcesInvalidated?.Invoke();
            SourcesInvalidated = null;
            foreach (GlyphAtlas atlas in this.atlases)
            {
                atlas.Image.Dispose();
            }

            foreach (StbFontFace face in this.faces.Values)
            {
                face.Dispose();
            }

            this.atlases.Clear();
            this.faces.Clear();
            this.sourcePaths.Clear();
            this.glyphs.Clear();
            this.metrics.Clear();
            this.metricIndices.Clear();
            this.runs.Clear();
            FontByteCount = 0;
        }

        private sealed unsafe class GlyphAtlas
        {
            private stbrp_context packer;
            public Image Image { get; }
            public object LifetimeOwner { get; }
            internal AtlasUse Use { get; } = new();

            internal long Bytes => (long)Image.TextureWidth * Image.TextureHeight * 4;
            public GlyphAtlas(RenderContext renderContext, object lifetimeOwner, int width, int height)
            {
                LifetimeOwner = lifetimeOwner;
                fixed (stbrp_context* context = &this.packer)
                {
                    stbrp_init_target(context, width, height, null, 0);
                }

                Image = renderContext.GraphicsDriver.CreateImage(width, height);
                byte[] clear = ArrayPool<byte>.Shared.Rent(width * height * 4);
                try
                {
                    clear.AsSpan(0, width * height * 4).Clear();
                    renderContext.GraphicsDriver.SetImageData(Image, new Rect(0, 0, width, height), clear);
                }
                catch
                {
                    Image.Dispose();
                    throw;
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(clear);
                }
            }

            public Rect? TryPack(int width, int height)
            {
                stbrp_rect rectangle = new()
                {
                    w = width,
                    h = height
                };
                fixed (stbrp_context* context = &this.packer)
                {
                    stbrp_pack_rects(context, &rectangle, 1);
                }

                return rectangle.was_packed != 0 ? new Rect(rectangle.x, rectangle.y, width, height) : null;
            }
        }

        private readonly record struct FontSourceKey(FontContentKey Content, NativeResidentBuffer Owner, int FaceIndex,
            string Location = null, string Anchors = null, bool Cff2Outlines = false);
        private readonly record struct FontContentKey(int Length, ulong A, ulong B, ulong C, ulong D);
    }

    internal sealed class AtlasUse { internal long Stamp; }
    internal readonly record struct StbCachedGlyph(Image Image, Rect Source, int X, int Y, AtlasUse AtlasUse);
}
