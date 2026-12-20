#nullable enable annotations
using WindEngine.Assets;
using WindEngine.Resources.Loading;

namespace WindEngine.Resources.Loaders
{
    public sealed class FontAssetLoader : IResourceLoader<FontAsset>, IResourcePreparer
    {
        public string Type => "wind.font";
        public bool CanShareAcrossViews => true;
        public int FormatVersion => 1;

        ResourcePreparation IResourcePreparer.Plan(IResourcePackage source, ResourceDescriptor descriptor)
        {
            // Keep the payload contract unchanged for custom packages.
            if (source is not AssetPackage package) return null;
            var blob = package.Describe(descriptor, out _);
            return new ResourcePreparation(0, () => package.Read(blob, borrow: false, resident: true), Load);
        }

        public FontAsset Load(ResourceLoadContext context, ResourcePayload payload)
        {
            int faceIndex = int.Parse(context.Descriptor.Properties.GetValueOrDefault("face_index") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
            return new FontAsset(payload.Bytes, faceIndex);
        }
    }
}
