namespace WindEngine
{
    /// <summary>Font data owned by a resource lease, with a selected TTC face.</summary>
    public sealed class FontAsset
    {
        public ReadOnlyMemory<byte> Bytes { get; }
        public int FaceIndex { get; }

        public FontAsset(ReadOnlyMemory<byte> bytes, int faceIndex = 0)
        {
            StbFontFace.ValidateFont(bytes.Span, faceIndex);
            Bytes = bytes;
            FaceIndex = faceIndex;
        }
    }

    public sealed class FontAssetLoader : IResourceLoader<FontAsset>
    {
        public string Type => "wind.font";
        public int FormatVersion => 1;

        public FontAsset Load(ResourceLoadContext context, ResourcePayload payload)
        {
            int faceIndex = int.Parse(context.Descriptor.Properties.GetValueOrDefault("face_index") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
            return new FontAsset(payload.Bytes, faceIndex);
        }

        public void Unload(FontAsset asset)
        {
        }
    }
}
