namespace WindEngine.Fonts.Rasterization
{
    internal readonly record struct GlyphKey(FontFace Face, int Glyph, float Pixels, GlyphPresentation Presentation,
        float BitmapPixels, bool VerticalBitmap);

    // Positions retain the immutable entry, never an index into a recyclable cache.
    internal sealed class GlyphEntry(GlyphKey key, GlyphMetrics metrics)
    {
        internal GlyphKey Key { get; } = key;
        internal GlyphMetrics Metrics { get; } = metrics;
    }

    internal sealed class GlyphMetricCache(object syncRoot, int capacity) : IDisposable
    {
        private bool disposed;
        private readonly Dictionary<GlyphKey, GlyphEntry> entries = new(512);
        internal int Count { get { lock (syncRoot) return entries.Count; } }

        internal GlyphEntry Get(FontFace face, int glyph, float pixels, GlyphPresentation presentation = GlyphPresentation.Default,
            float? bitmapPixels = null, bool verticalBitmap = false)
        {
            lock (syncRoot)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                ObjectDisposedException.ThrowIf(face.IsDisposed, face);
                // Select strikes at logical size, independently of the raster zoom.
                verticalBitmap &= face.HasVerticalBitmapStrikeMetrics;
                float strike = verticalBitmap || face.HasBitmapStrikeMetrics ? bitmapPixels ?? pixels / FontCache.Resolution : 0;
                GlyphKey key = new(face, glyph, pixels, presentation, strike, verticalBitmap);
                if (entries.TryGetValue(key, out var hit)) return hit;
                var metrics = face.GetMetrics(glyph, pixels, presentation, strike, verticalBitmap) with
                {
                    BitmapPixels = strike, Presentation = presentation, VerticalBitmap = verticalBitmap
                };
                if (entries.Count >= capacity) entries.Clear();
                return entries[key] = new(key, metrics);
            }
        }

        internal void Invalidate(HashSet<FontFace> retired)
        {
            lock (syncRoot)
                foreach (var key in entries.Keys)
                    if (retired.Contains(key.Face)) entries.Remove(key);
        }

        public void Dispose()
        {
            lock (syncRoot)
            {
                disposed = true;
                entries.Clear();
            }
        }
    }
}
