using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using System.Buffers;
using WindEngine.Fonts.Rasterization;
using WindEngine.Textures;

namespace WindEngine.Fonts.Atlas
{
    // Driver uploads can dispatch to a different thread. Detach pages under the CPU lock,
    // but release them outside it and only after the last outstanding upload.
    internal sealed class GlyphAtlasCache(RenderContext renderContext, object syncRoot) : IDisposable
    {
        private readonly record struct RasterKey(GlyphKey Glyph, int Radius, bool Smoothing, bool BlackOutline,
            float Inset, bool IntrinsicColor, Color Foreground);
        private readonly Dictionary<RasterKey, AtlasGlyph> glyphs = new(512);
        private readonly List<GlyphAtlas> atlases = new(4);
        private List<GlyphAtlas> deferred;
        private bool disposed;
        private object SyncRoot => syncRoot;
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

        internal void Invalidate(HashSet<FontFace> faces)
        {
            List<GlyphAtlas> retired = new();
            lock (SyncRoot)
            {
                foreach (var key in glyphs.Keys)
                    if (faces.Contains(key.Glyph.Face)) glyphs.Remove(key);
                foreach (var page in atlases)
                    if (faces.Any(face => face.LifetimeOwner == page.LifetimeOwner)) retired.Add(page);
                foreach (var page in retired) atlases.Remove(page);
            }
            Release(retired);
        }

        public void Dispose()
        {
            List<GlyphAtlas> retired;
            lock (SyncRoot)
            {
                if (disposed) return;
                disposed = true;
                retired = new(atlases);
                atlases.Clear();
                glyphs.Clear();
            }
            Release(retired);
        }

        private void FinishUpload()
        {
            List<GlyphAtlas> pending;
            lock (SyncRoot)
            {
                if (--writingAtlas != 0 || deferred == null) return;
                pending = deferred;
                deferred = null;
            }
            Release(pending);
        }

        private void Release(List<GlyphAtlas> retired)
        {
            if (retired.Count == 0) return;
            lock (SyncRoot)
            {
                if (writingAtlas != 0)
                {
                    (deferred ??= []).AddRange(retired);
                    return;
                }
            }
            DisposalBatch cleanup = new();
            foreach (var page in retired) cleanup.Run(page.Image.Dispose);
            cleanup.ThrowIfFailed();
        }

        public AtlasGlyph GetGlyph(GlyphEntry entry, int radius, bool smoothing, bool blackOutline, float inset = 0f, bool intrinsicColor = true, Color foreground = default)
        {
            RasterKey key;
            AtlasGlyph cached;
            GlyphMetrics glyph;
            lock (SyncRoot)
            {
                ObjectDisposedException.ThrowIf(disposed || entry.Key.Face.IsDisposed, this);
                glyph = entry.Metrics;
                key = new(entry.Key, radius, smoothing, blackOutline, inset, glyph.HasColor && intrinsicColor,
                    glyph.Paint?.UsesForeground == true && intrinsicColor ? new Color(foreground.Red, foreground.Green, foreground.Blue) : default);
                if (this.glyphs.TryGetValue(key, out cached))
                {
                    cached.AtlasUse.Stamp = Interlocked.Increment(ref atlasClock);
                    return cached;
                }
                writingAtlas++;
            }
            try { return Upload(key, glyph, foreground); }
            finally { FinishUpload(); }
        }

        private AtlasGlyph Upload(RasterKey key, GlyphMetrics glyph, Color foreground)
        {
            AtlasGlyph cached;
            var (_, radius, smoothing, blackOutline, inset, intrinsicColor, _) = key;
            int insetPadding = GlyphRasterizer.GetInsetPadding(inset);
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
                    ObjectDisposedException.ThrowIf(disposed || glyph.Face.IsDisposed, this);
                    GlyphRasterizer.RasterizeGlyph(glyph, radius, smoothing, blackOutline, output, insetPadding, intrinsicColor, foreground);
                }

                if (inset > 0f)
                {
                    FontInset.RasterizeRim(output, width, height, inset * FontCache.Resolution);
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
                    GlyphAtlas created = new(renderContext, glyph.Face.LifetimeOwner,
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
                renderContext.GraphicsDriver.SetImageData(atlas.Image, destination, pixels);
                lock (SyncRoot)
                {
                    ObjectDisposedException.ThrowIf(this.disposed || glyph.Face.IsDisposed, this);
                    if (!this.glyphs.TryGetValue(key, out cached))
                    {
                        cached = new AtlasGlyph(atlas.Image, destination, glyph.X - padding, glyph.Y - padding, atlas.Use);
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

    }
}
