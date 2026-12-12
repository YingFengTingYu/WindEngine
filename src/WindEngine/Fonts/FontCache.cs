using WindEngine.Graphics.Rendering;
using WindEngine.Fonts.Atlas;
using WindEngine.Fonts.Rasterization;
using WindEngine.Fonts.Sources;
using WindEngine.Text.Shaping;

namespace WindEngine.Fonts
{
    internal sealed class FontCache : IDisposable
    {
        public const float Resolution = 2f;
        internal const int RunCapacity = 128;
        private readonly List<ShapingRun> runs = new(32);
        private volatile bool disposed;
        internal object SyncRoot { get; } = new();
        internal FontFaceStore Sources { get; }
        internal GlyphMetricCache Metrics { get; }
        internal GlyphAtlasCache Atlas { get; }
        internal bool IsDisposed => disposed;
        internal event Action SourcesInvalidated;

        internal FontCache(RenderContext context, int paletteIndex = 0, int metricCapacity = 8192)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(metricCapacity);
            Sources = new(SyncRoot, paletteIndex, InvalidateFaces);
            Metrics = new(SyncRoot, metricCapacity);
            Atlas = new(context, SyncRoot);
        }

        private void InvalidateFaces(HashSet<FontFace> retired)
        {
            lock (SyncRoot)
            {
                if (disposed) return;
                runs.RemoveAll(run => run.UsesAny(retired));
                Metrics.Invalidate(retired);
            }
            DisposalBatch cleanup = new();
            cleanup.Run(() => Atlas.Invalidate(retired));
            NotifyInvalidation(cleanup);
            cleanup.ThrowIfFailed();
        }

        private void NotifyInvalidation(DisposalBatch cleanup)
        {
            if (SourcesInvalidated is not { } listeners) return;
            foreach (Action listener in listeners.GetInvocationList()) cleanup.Run(listener);
        }

        public ShapingRun GetRun(ReadOnlySpan<FontFace> runFaces, float pixels, float spacing, bool legacy, ReadOnlySpan<float> sourceScales = default, string language = null, FontFallbackChain fallbacks = null, FontFeatureSettings features = null)
        {
            lock (SyncRoot)
            {
                ObjectDisposedException.ThrowIf(this.disposed, this);
                foreach (ShapingRun run in this.runs)
                {
                    if (run.Language == language && run.Fallbacks == fallbacks && FontFeatureSettings.Match(run.Features, features) && run.Matches(runFaces, pixels, spacing, legacy, sourceScales))
                    {
                        return run;
                    }
                }

                ShapingRun created = new(this, runFaces.ToArray(), pixels, spacing, legacy, sourceScales.ToArray(), language, fallbacks, features);
                if (runs.Count >= RunCapacity) runs.RemoveAt(0);
                this.runs.Add(created);
                return created;
            }
        }

        public void Dispose()
        {
            lock (SyncRoot)
            {
                if (disposed) return;
                disposed = true;
                Sources.Dispose();
                Metrics.Dispose();
                runs.Clear();
            }
            DisposalBatch cleanup = new();
            NotifyInvalidation(cleanup);
            SourcesInvalidated = null;
            cleanup.Dispose(Atlas);
            cleanup.ThrowIfFailed();
        }
    }
}
