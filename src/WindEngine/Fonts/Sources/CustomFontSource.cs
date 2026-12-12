using WindEngine.Graphics.Rendering;
using WindEngine.Fonts.OpenType;
using WindEngine.Resources;

namespace WindEngine.Fonts.Sources
{
    // The lease must outlive every view of the asset, including variable instances.
    internal sealed class CustomFontSource(RenderContext render, IDisposable lease, FontStyleDefinition definition,
        Func<string, FontAsset> resolve, FontFaceRequest request) : IDisposable
    {
        internal FontCache Cache { get; } = new(render, request?.PaletteIndex ?? definition?.PaletteIndex ?? 0);

        internal FontFace Read(string id)
        {
            FontAsset asset = resolve(id);
            if (asset == null) return null;
            bool primary = definition == null || id == definition.Font || id == definition.Sources?.FirstOrDefault()?.Resource;
            if (primary && (request != null || definition?.Axes != null))
            {
                var axes = new Dictionary<string, float>(definition?.Axes ?? [], StringComparer.Ordinal);
                foreach (var axis in asset.GetVariationAxes())
                {
                    if (request == null || axes.ContainsKey(axis.Tag)) continue;
                    if (axis.Tag == "wght") axes.Add(axis.Tag, request.Weight);
                    if (axis.Tag == "wdth") axes.Add(axis.Tag, request.Width);
                    if (axis.Tag == "ital") axes.Add(axis.Tag, request.Italic ? 1 : 0);
                }
                if (request?.Axes != null)
                    foreach (var (tag, value) in request.Axes) axes[tag] = value;
                if (axes.Count > 0 && FontVariations.Instantiate(asset, axes, out var location, out var phantoms,
                    out bool cff2Outlines) is { } instance)
                    return Cache.Sources.LoadFace(instance, location: location, phantoms: phantoms, cff2Outlines: cff2Outlines);
            }
            return Cache.Sources.LoadResidentFace(asset.Bytes, asset.FaceIndex);
        }

        public void Dispose()
        {
            DisposalBatch cleanup = new();
            cleanup.Dispose(Cache);
            cleanup.Dispose(lease);
            cleanup.ThrowIfFailed();
        }
    }
}
