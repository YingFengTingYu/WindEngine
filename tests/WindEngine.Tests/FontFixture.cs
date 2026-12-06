using WindEngine;

internal static class FontFixture
{
    internal static Stream Open(string file) =>
        typeof(FontFixture).Assembly.GetManifestResourceStream("fixture." + file)
        ?? File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "text", file));

    internal static ResourceRef<FontAsset> Mount(ResourceManager resources, string package, string file)
    {
        var id = new ResourceId(package, "Font");
        resources.Mount(new FontPackage(id, file));
        return resources.Get<FontAsset>(id);
    }

    private sealed class FontPackage(ResourceId id, string file) : IResourcePackage
    {
        public string Name => id.Package;
        public IReadOnlyList<ResourceDescriptor> Descriptors { get; } = [new(id, "wind.font", 1, "fonts", file)];

        public ResourcePayload Acquire(ResourceDescriptor descriptor)
        {
            using var source = Open(descriptor.Path);
            using var bytes = new MemoryStream();
            source.CopyTo(bytes);
            return new(bytes.ToArray());
        }

        public void Dispose() { }
    }
}
