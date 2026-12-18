namespace WindEngine.Resources.Loaders
{
    public sealed class BinaryResourceLoader : IResourceLoader<BinaryResource>
    {
        public string Type => "wind.binary";
        public bool CanShareAcrossViews => true;
        public int FormatVersion => 1;

        public BinaryResource Load(ResourceLoadContext context, ResourcePayload payload) => new(payload.Bytes);
    }
}
