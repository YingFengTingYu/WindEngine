using System.Text;
using WindEngine;
using WindEngine.Assets.Delivery;
using WindEngine.Assets.Storage;
using WindEngine.Resources;
using WindEngine.Resources.Loaders;

internal static class ResourceVariantTests
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private sealed record Scene(string Name);
    private sealed class SceneLoader : IResourceLoader<Scene>
    {
        public string Type => "test.scene";
        public int FormatVersion => 1;
        public Scene Load(ResourceLoadContext context, ResourcePayload payload) =>
            new(Encoding.UTF8.GetString(context.Require<BinaryResource>("game:Logo").Bytes.Span));
    }

    private sealed class Scenes : IResourcePackage
    {
        public string Name => "levels";
        public IReadOnlyList<ResourceDescriptor> Descriptors { get; } =
            [new(new("levels", "Menu"), "test.scene", 1, "scene", "menu", dependencies: ["game:Logo"])];
        public ResourcePayload Acquire(ResourceDescriptor descriptor, ResourcePayloadUsage usage) => new(Array.Empty<byte>());
        public void Dispose() { }
    }

    public static void Run()
    {
        var dir = Directory.CreateTempSubdirectory();
        try { Verify(dir.FullName); }
        finally { dir.Delete(true); }
    }

    private static void Verify(string directory)
    {
        string At(string path) => Path.Combine(directory, path);
        foreach (var name in new[] { "base", "hant", "large", "low", "ja", "override" })
            File.WriteAllText(At(name), name);
        const string manifest = """
            {"package":"game","namespace":"Demo","class":"Content",
             "userPacks":{"gameId":"game","resourceApiVersion":1,"groups":["menu"]},
             "resources":[
               {"id":"Logo","group":"menu","type":"wind.binary","source":"base","variants":[
                 {"locale":"zh-Hant","source":"hant","bundle":"tw"},
                 {"locale":"zh-Hant","scale":3,"source":"large","bundle":"tw3"},
                 {"locale":"zh-Hant","quality":"low","source":"low","bundle":"twlow"},
                 {"locale":"ja","resource":"Japanese","bundle":"jp"}]},
               {"id":"Japanese","group":"menu","type":"wind.binary","source":"ja"},
               {"id":"Custom","group":"other","type":"wind.binary","source":"override"}]}
            """;
        int Build(string text)
        {
            File.WriteAllText(At("game.json"), text);
            return WindEngine.Build.Program.Main(["bundle", At("game.json"), At("game.catalog"), "--code", At("Game.cs")]);
        }
        Check(Build(manifest) == 0, "compile");
        Check(!File.ReadAllText(At("Game.cs")).Contains("__variant_") ||
            !File.ReadAllText(At("Game.cs")).Contains(" @Logo__variant_"), "one public property");
        var files = new LooseAssetStorage(directory);
        using var manager = new ResourceManager();
        manager.Register(new BinaryResourceLoader());
        manager.Register(new SceneLoader());
        var package = manager.MountAssetCatalog("game", "game.catalog", files);
        manager.Mount(new Scenes());
        using var localization = new Localization(manager);
        ResourceId id = new("game", "Logo");
        var logo = manager.Get<BinaryResource>(id);
        var scene = manager.Get<Scene>(new("levels", "Menu"));
        using var original = scene.Load();
        using var held = logo.Load();
        using var live = logo.Bind();
        using var bindings = new ResourceBindings(manager.CreateView());
        using var viewHandle = bindings.Bind<BinaryResource>(id);
        string Text(BinaryResource data) => Encoding.UTF8.GetString(data.Bytes.Span);
        using var exact = manager.GetExact<BinaryResource>(id).Bind();
        var numbers = new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = "!" };
        localization.SetCulture("zh-HK", [], numbers);
        Check(localization.NumberFormat.NumberDecimalSeparator == "!" && Text(exact.Value) == "base", "format and exact handle");
        Check(Text(live.Value) == "hant" && Text(viewHandle.Value) == "hant", "script fallback");
        using var current = scene.Load();
        Check(current.Value.Name == "hant" && original.Value.Name == "base" && Text(held.Value) == "base", "pinned graph");
        manager.SetDisplay(2);
        Check(Text(live.Value) == "large" && logo.Bundle == "tw3", "smallest sufficient scale");
        manager.SetDisplay(4, "low");
        Check(Text(live.Value) == "low", "quality before scale");
        using (var preload = logo.BeginGroupPreload())
        {
            while (!preload.Advance(TimeSpan.FromSeconds(1))) { }
            Check(manager.CaptureResidency("game").Count(r => r.PreloadLeaseCount > 0) == 1, "selected preload only");
        }
        localization.SetCulture("ja-JP");
        Check(Text(live.Value) == "ja", "existing target");
        using (var view = manager.CreateView(overrides: new Dictionary<ResourceId, ResourceId>
               { [new("game", "Japanese")] = new("game", "Custom") }))
        using (var replacement = view.Get<BinaryResource>(id).Load())
            Check(Text(replacement.Value) == "override", "specific override");

        string large = package.Catalog.Bundles.Single(b => b.Name == "tw3").Hash + ".bundle";
        File.Move(At(large), At(large + ".offline"));
        using var delivery = AssetDelivery.OpenSelectedAsync(manager.Selection, "game", "game.catalog", files, null,
            AssetNetworkPolicy.Offline).GetAwaiter().GetResult();
        delivery.PrepareResourcesAsync(["Logo"], manager.Selection).GetAwaiter().GetResult();
        manager.SetDisplay(2);
        try { localization.SetCulture("zh-HK"); throw new Exception("Missing variant should fail."); }
        catch (IOException) { }
        Check(localization.Culture == "ja-JP" && Text(live.Value) == "ja" && logo.Bundle == "jp", "rollback");
        // A separate physical page lets the engine prepare just the selected pixels.
        byte[] pixels = new byte[18 + 3 * 4];
        pixels[2] = 2;
        pixels[12] = pixels[14] = 2;
        pixels[16] = 24;
        File.WriteAllBytes(At("base.tga"), pixels);
        pixels[18] = 255;
        File.WriteAllBytes(At("alt.tga"), pixels);
        Check(Build("""
            {"package":"game","namespace":"Demo","class":"Content","resources":[],
             "atlases":[{"id":"Sheet","group":"ui","maxSize":8,"images":[
               {"id":"Icon","source":"base.tga","variants":[{"source":"alt.tga","locale":"ja","bundle":"icons-ja"}]}]}]}
            """) == 0, "compile atlas");
        using var sprites = new ResourceManager();
        sprites.MountAssetCatalog("game", "game.catalog", files);
        sprites.Select(new ResourceSelection("ja-JP"));
        var icon = sprites.Describe(sprites.Match(new("game", "Icon")).PhysicalId);
        Check(icon.Bundle == "icons-ja" && sprites.Describe(new("game", icon.Properties["atlas"])).Bundle == icon.Bundle,
            "selected sprite and page in matching bundle");
        Check(Build(manifest.Replace("\"ja\",\"resource\"", "\"zh-hant\",\"resource\"")) != 0, "reject duplicate variants");
    }
}
