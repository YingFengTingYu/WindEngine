namespace WindEngine.Resources.Loaders
{
    public sealed class FontAssetLoader : IResourceLoader<FontAsset>
    {
        public string Type => "wind.font";
        public int FormatVersion => 1;

        public FontAsset Load(ResourceLoadContext context, ResourcePayload payload)
        {
            int faceIndex = int.Parse(context.Descriptor.Properties.GetValueOrDefault("face_index") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
            return new FontAsset(payload.Bytes, faceIndex);
        }
    }
}
