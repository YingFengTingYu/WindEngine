namespace WindEngine.Resources
{
    public sealed record BinaryResource(ReadOnlyMemory<byte> Bytes);
    public sealed class BinaryResourceLoader : IResourceLoader<BinaryResource>
    {
        public string Type => "wind.binary";
        public int FormatVersion => 1;

        public BinaryResource Load(ResourceLoadContext context, ResourcePayload payload) => new(payload.Bytes);
    }
}
