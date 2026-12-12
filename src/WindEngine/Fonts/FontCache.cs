using System.Buffers;
using WindEngine.Textures;
using static StbTrueTypeSharp.StbTrueType;

namespace WindEngine
{
    internal sealed class FontCache : IDisposable
    {
        private readonly RenderContext renderContext;
        internal FontFaceStore Sources { get; }
        public FontCache(RenderContext context, int paletteIndex = 0)
        {
            renderContext = context ?? throw new ArgumentNullException(nameof(context));
            Sources = new(SyncRoot, paletteIndex, InvalidateFaces);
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
        private readonly Dictionary<(FontFace Face, int Glyph, float Pixels, GlyphPresentation Presentation, float BitmapPixels, bool VerticalBitmap), int> metricIndices = new(512);
        private readonly Dictionary<int, StbGlyphMetrics> metrics = new(512);
        private int nextMetricIndex;
        internal event Action SourcesInvalidated;
        private readonly Dictionary<(int Index, int Radius, bool Smoothing, bool BlackOutline, float Inset, bool IntrinsicColor, Color Foreground), StbCachedGlyph> glyphs = new(512);
        private readonly List<GlyphAtlas> atlases = new(4);
        private readonly List<StbFontRun> runs = new(32);
        internal object SyncRoot { get; } = new();
        public bool IsDisposed => this.disposed;
        public int FaceCount => Sources.Count;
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

        private void InvalidateFaces(HashSet<FontFace> retiredFaces)
        {
            List<GlyphAtlas> retiredAtlases = new();
            lock (SyncRoot)
            {
                if (disposed) return;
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
                    if (retiredFaces.Any(face => atlas.LifetimeOwner == face.LifetimeOwner))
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

        public int GetMetricIndex(FontFace face, int glyph, float pixels, GlyphPresentation presentation = GlyphPresentation.Default,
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

        public StbFontRun GetRun(ReadOnlySpan<FontFace> runFaces, float pixels, float spacing, bool legacy, ReadOnlySpan<float> sourceScales = default, string language = null, FontFallbackChain fallbacks = null, FontFeatureSettings features = null)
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
                        throw new ObjectDisposedException(nameof(FontFace));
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
                Sources.Dispose();
                this.glyphs.Clear();
                this.metrics.Clear();
                this.metricIndices.Clear();
                this.runs.Clear();
            }

            DisposalBatch cleanup = new();
            cleanup.Run(() => SourcesInvalidated?.Invoke());
            SourcesInvalidated = null;
            foreach (GlyphAtlas atlas in this.atlases) cleanup.Run(atlas.Image.Dispose);
            this.atlases.Clear();
            cleanup.ThrowIfFailed();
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

    }

    internal sealed class AtlasUse { internal long Stamp; }
    internal readonly record struct StbCachedGlyph(Image Image, Rect Source, int X, int Y, AtlasUse AtlasUse);
}
