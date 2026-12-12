using WindEngine.Resources;

namespace WindEngine.Fonts.Sources
{
    internal sealed class DefaultFontSources(EngineResources engineResources, FontCache data) : IDisposable
    {
        private readonly Dictionary<ResourceRef<FontAsset>, ResourceLease<FontAsset>> leases = new();
        private readonly Dictionary<int, FontFallbackChain> fallbackChains = new();
        private bool disposed;
        public int LoadedDefaultFontCount { get { lock (leases) return leases.Count; } }
        internal FontFallbackChain GetFallbacks(int faceIndex)
        {
            if (!fallbackChains.TryGetValue(faceIndex, out var chain))
            {
                ResourceRef<FontAsset>[] resources = [engineResources.NotoSansCjk, engineResources.NotoColorEmoji, engineResources.Unifont, engineResources.UnifontUpper];
                chain = new(slot =>
                {
                    var resource = resources[slot];
                    ResourceLease<FontAsset> lease;
                    lock (leases)
                    {
                        ObjectDisposedException.ThrowIf(disposed, this);
                        if (!leases.TryGetValue(resource, out lease)) leases.Add(resource, lease = resource.Load());
                    }
                    return data.Sources.LoadResidentFace(lease.Value.Bytes, slot == 0 ? faceIndex : lease.Value.FaceIndex);
                }, slot =>
                {
                    if (!resources[slot].Entry.Descriptor.Properties.TryGetValue("layout_metrics", out string metrics))
                        return null;
                    using var decoder = new ZstdSharp.Decompressor();
                    return data.Sources.LoadFace(decoder.Unwrap(Convert.FromBase64String(metrics), 64 * 1024 * 1024));
                }, hasVerticalMeasurement: resources.Skip(1).All(resource =>
                    resource.Entry.Descriptor.Properties.GetValueOrDefault("layout_metrics_version") == "2"));
                fallbackChains.Add(faceIndex, chain);
            }
            return chain;
        }

        public void Dispose()
        {
            DisposalBatch cleanup = new();
            lock (leases)
            {
                if (disposed) return;
                disposed = true;
                foreach (var lease in leases.Values) cleanup.Dispose(lease);
                leases.Clear();
                fallbackChains.Clear();
            }
            cleanup.ThrowIfFailed();
        }
    }
}
