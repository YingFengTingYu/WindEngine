using System.Security.Cryptography;
using WindEngine.Fonts.OpenType;
using WindEngine.Resources.Loaders;
using WindEngine;
using WindEngine.Resources;
using WindEngine.Text.Unicode;

internal static class FontFixture
{
    internal static void EngineLanguageTable()
    {
        if (typeof(EngineResources).Assembly.GetManifestResourceNames().Any(name => name.Contains("OpenTypeLanguages")))
            throw new Exception("The language table must not be embedded in WindEngine.");
        OpenTypeLanguages table;
        using (var manager = new ResourceManager(TestApp.OpenAssets))
        {
            manager.Register(new FontAssetLoader());
            manager.Register(new BinaryResourceLoader());
            var package = manager.MountAssetCatalog("engine", "engine.catalog");
            var resources = new EngineResources(manager);
            var fonts = package.GetBlobBundleFile(nameof(EngineResources.NotoSansCjk));
            foreach (var id in new[] { "NotoSansCjk", "NotoColorEmoji", "Unifont", "UnifontUpper",
                "Unicode18", "ThaiDictionary", "BurmeseDictionary", "OpenTypeLanguages" })
            {
                var record = package.Catalog.Resources.Single(item => item.Id == id);
                if (record.Group != "engine_fonts" || record.BlobBundle != "main" || package.GetBlobBundleFile(id) != fonts)
                    throw new Exception($"Unexpected font bundle for {id}.");
            }
            using (var lease = resources.OpenTypeLanguages.Load())
                if (Convert.ToHexString(SHA256.HashData(lease.Value.Bytes.Span)) !=
                    "1985E1B750644334BDF2ADB8B65D7A118EB6FCC60666B0EE23D508E94DCD1683")
                    throw new Exception("The published OpenType registry differs from the source.");
            table = OpenTypeLanguages.Load(resources);
            Console.WriteLine($"Verified OpenTypeLanguages, engine_fonts/main, {fonts}");
        }

        // The parsed strings survive the lease and the manager. Standalone workers must never
        // request a resource from the application's thread-confined manager.
        static void Check(OpenTypeLanguages languages)
        {
            foreach (var (name, face, tags) in new (string, int, string)[] {
                ("aba", 2, null), ("qzz", 2, "QZZ "), ("acf", 2, "FAN CPP "), ("fre", 2, "FRA "),
                ("fra", 2, "FRA "), ("jpn", 0, "JAN "), ("kor", 1, "KOR KOH "), ("zh-yue", 4, "ZHH ZHT "),
                ("zh_Hant_MO", 4, "ZHTMZHH ZHT "), ("chi-TW", 3, "ZHT "), ("zh-Hans-HK", 2, "ZHS ") })
                if (languages.Resolve(name) != (face, tags)) throw new Exception($"Registry entry for {name}.");
        }
        Check(table);
        if (!OperatingSystem.IsBrowser())
            Parallel.For(0, 32, _ => { Check(table); Check(OpenTypeLanguages.Standalone); });
    }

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
        MountTextTables(resources, words, null);
        return new(new EngineResources(resources));
    }

    internal static void MountTextTables(ResourceManager resources, string words, string languages)
    {
        resources.Register(new FontAssetLoader());
        resources.Register(new BinaryResourceLoader());
        resources.Mount(new DictionaryPackage(words, languages));
    }

    private sealed class DictionaryPackage(string words, string languages) : IResourcePackage
    {
        public string Name => "engine";
        public IReadOnlyList<ResourceDescriptor> Descriptors { get; } =
        [
            Describe(nameof(EngineResources.NotoSansCjk), "wind.font"), Describe(nameof(EngineResources.NotoColorEmoji), "wind.font"),
            Describe(nameof(EngineResources.Unifont), "wind.font"), Describe(nameof(EngineResources.UnifontUpper), "wind.font"),
            Describe(nameof(EngineResources.Unicode18), "wind.binary"), Describe(nameof(EngineResources.ThaiDictionary), "wind.binary"),
            Describe(nameof(EngineResources.BurmeseDictionary), "wind.binary"), Describe(nameof(EngineResources.OpenTypeLanguages), "wind.binary")
        ];

        private static ResourceDescriptor Describe(string name, string type) => new(new("engine", name), type, 1, "text", name);
        public ResourcePayload Acquire(ResourceDescriptor descriptor, ResourcePayloadUsage usage = ResourcePayloadUsage.Retained) =>
            descriptor.Id.Name switch
            {
                nameof(EngineResources.ThaiDictionary) => new(System.Text.Encoding.UTF8.GetBytes(words)),
                nameof(EngineResources.OpenTypeLanguages) when languages != null => new(System.Text.Encoding.UTF8.GetBytes(languages)),
                _ => throw new InvalidOperationException($"Unexpected fixture resource {descriptor.Id}.")
            };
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
