using WindEngine.Resources.Loaders;
using WindEngine;
using WindEngine.Resources;
using WindEngine.Text.Unicode;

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

    internal static DictionaryLineBreaks MountThaiDictionary(ResourceManager resources, string words)
    {
        resources.Register(new FontAssetLoader());
        resources.Register(new BinaryResourceLoader());
        resources.Mount(new DictionaryPackage(words));
        return new(new EngineResources(resources));
    }

    private sealed class DictionaryPackage(string words) : IResourcePackage
    {
        public string Name => "engine";
        public IReadOnlyList<ResourceDescriptor> Descriptors { get; } =
        [
            Describe(nameof(EngineResources.NotoSansCjk), "wind.font"), Describe(nameof(EngineResources.NotoColorEmoji), "wind.font"),
            Describe(nameof(EngineResources.Unifont), "wind.font"), Describe(nameof(EngineResources.UnifontUpper), "wind.font"),
            Describe(nameof(EngineResources.Unicode18), "wind.binary"), Describe(nameof(EngineResources.ThaiDictionary), "wind.binary"),
            Describe(nameof(EngineResources.BurmeseDictionary), "wind.binary")
        ];

        private static ResourceDescriptor Describe(string name, string type) => new(new("engine", name), type, 1, "text", name);
        public ResourcePayload Acquire(ResourceDescriptor descriptor, ResourcePayloadUsage usage = ResourcePayloadUsage.Retained) => descriptor.Id.Name == nameof(EngineResources.ThaiDictionary)
            ? new(System.Text.Encoding.UTF8.GetBytes(words)) : throw new InvalidOperationException($"Unexpected fixture resource {descriptor.Id}.");
        public void Dispose() { }
    }

    private sealed class FontPackage(ResourceId id, string file) : IResourcePackage
    {
        public string Name => id.Package;
        public IReadOnlyList<ResourceDescriptor> Descriptors { get; } = [new(id, "wind.font", 1, "fonts", file)];

        public ResourcePayload Acquire(ResourceDescriptor descriptor, ResourcePayloadUsage usage = ResourcePayloadUsage.Retained)
        {
            using var source = Open(descriptor.Path);
            using var bytes = new MemoryStream();
            source.CopyTo(bytes);
            return new(bytes.ToArray());
        }

        public void Dispose() { }
    }
}
