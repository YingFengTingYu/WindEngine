using System.Text;
using WindEngine;
using WindEngine.Assets.Delivery;
using WindEngine.Assets.Storage;
using WindEngine.Resources;
using WindEngine.Resources.Loaders;
using WindEngine.Build;
using WindEngine.ResourcePacks;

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
                 {"locale":"ja","source":"ja","bundle":"jp"}]},
               {"id":"Custom","group":"other","type":"wind.binary","source":"override"}]}
            """;
        int Build(string text)
        {
            File.WriteAllText(At("game.json"), text);
            return WindEngine.Build.Program.Main(["bundle", At("game.json"), At("game.catalog"), "--code", At("Game.cs")]);
        }
        Check(Build(manifest) == 0, "compile");
        string generated = File.ReadAllText(At("Game.cs"));
        Check(generated.Contains(" @Logo ") && !generated.Contains("__variant_"), "one public property");
        var files = new LooseAssetStorage(directory);
        using var manager = new ResourceManager();
        manager.Register(new BinaryResourceLoader());
        manager.Register(new SceneLoader());
        var package = manager.MountAssetCatalog("game", "game.catalog", files);
        Check(package.Descriptors.Count == 2 && package.Catalog.Resources.Count == 2 &&
            manager.Describe(new("game", "Logo")).Variants.Count == 5, "one address and descriptor per resource");
        Check(!package.Catalog.Resources.Any(r => r.Variants.Any(v => v.Properties?.Keys.Any(k =>
            k.StartsWith("wind.variant.", StringComparison.Ordinal)) == true)), "no property redirects");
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
        Check(logo.Id == id && manager.Match(id).Fallback.HasFlag(ResourceFallback.ParentLanguage) &&
            manager.Match(id).Variant?.Locale == "zh-hant", "stable identity and fallback diagnostics");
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
        using (var view = manager.CreateView(replacements: [new(id, new("game", "Custom"), new("ja"))]))
        using (var replacement = view.Get<BinaryResource>(id).Load())
            Check(Text(replacement.Value) == "override", "specific override");

        var profile = GameProfile.Parse(File.ReadAllText(At("game.wprofile")));
        Check(profile.Resources.Single().Variants?.Length == 5, "one replacement target with five sources");
        var project = new PackManifest
        {
            Id = "local", Name = "Local", GameId = "game", Resources =
            [
                new("any", "wind.binary", "override", "game:Logo"),
                new("japanese", "wind.binary", "low", "game:Logo") { Variant = new("ja") }
            ]
        };
        PlayerPackBuilder.Build(directory, project, profile, At("local.wpack"));
        using (var packs = new ResourcePackManager(manager, profile, new PackOptions { AllowResourcePacks = true }))
        {
            using var selection = packs.Prepare([At("local.wpack")]);
            packs.Apply(selection);
            using var slot = packs.Bind<BinaryResource>(id);
            Check(Text(slot.Value) == "low" && packs.GetOverrideChain(id).Count == 3, "specific pack replacement");
            localization.SetCulture("en");
            Check(Text(slot.Value) == "override" && packs.GetOverrideChain(id).Count == 2, "all-source replacement");
            localization.SetCulture("ja-JP");
            Check(Text(slot.Value) == "low", "pack follows selection");
        }
        project.Resources[1] = project.Resources[1] with { Variant = new("fr") };
        try { project.Validate(profile); throw new Exception("Unexpected replacement target."); }
        catch (InvalidDataException) { }
        string large = package.Catalog.Bundles.Single(b => b.Name == "tw3").Hash + ".bundle";
        File.Move(At(large), At(large + ".offline"));
        using var delivery = AssetDelivery.OpenSelectedAsync(manager.Selection, "game", "game.catalog", files, null,
            AssetNetworkPolicy.Offline).GetAwaiter().GetResult();
        var plan = delivery.PlanResourcesAsync(["Logo"], manager.Selection).GetAwaiter().GetResult();
        var japanese = package.Catalog.Bundles.Single(b => b.Name == "jp");
        Check(plan.BundleCount == 1 && plan.CachedBytes == japanese.Length && plan.DownloadBytes == 0,
            "offline plan should exclude unavailable variants");
        plan.ExecuteAsync().GetAwaiter().GetResult();
        Check(plan.Progress.Bundle == "jp" && plan.Progress.ReadyBundles == 1, "selected variant plan");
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
             "userPacks":{"gameId":"game","resourceApiVersion":1,"groups":["ui"]},
             "atlases":[{"id":"Sheet","group":"ui","maxSize":8,"images":[
               {"id":"Icon","source":"base.tga","variants":[{"source":"alt.tga","locale":"ja","bundle":"icons-ja","logicalWidth":4,"logicalHeight":4}]}]}]}
            """) == 0, "compile atlas");
        var iconTarget = GameProfile.Parse(File.ReadAllText(At("game.wprofile"))).Resources.Single();
        Check(iconTarget.Width == 2 && iconTarget.ForVariant(new("ja")).Width == 4, "variant-specific replacement size");
        using var sprites = new ResourceManager();
        sprites.MountAssetCatalog("game", "game.catalog", files);
        sprites.Select(new ResourceSelection("ja-JP"));
        var icon = sprites.Describe(new("game", "Icon"));
        Check(icon.Bundle == "icons-ja" && sprites.Describe(new("game", icon.Properties["atlas"])).Bundle == icon.Bundle,
            "selected sprite and page in matching bundle");
        Check(Build("""
            {"package":"game","namespace":"Demo","class":"Content","resources":[
              {"id":"Sparse","group":"menu","type":"wind.binary","variants":[{"locale":"ja","source":"ja"}]}]}
            """) == 0 && File.ReadAllText(At("Game.cs")).Contains(" @Sparse "), "generate sparse accessor");
        using var optional = new ResourceManager();
        optional.Register(new BinaryResourceLoader());
        optional.MountAssetCatalog("game", "game.catalog", files);
        ResourceId sparseId = new("game", "Sparse");
        var sparse = optional.Get<BinaryResource>(sparseId);
        Check(!optional.TryGet<BinaryResource>(sparseId, out _) &&
            optional.Match(sparseId).Fallback == ResourceFallback.Unavailable, "no implicit default source");
        optional.Select(new ResourceSelection("ja"));
        using var sparseLease = sparse.Load();
        Check(Text(sparseLease.Value) == "ja" && sparse.Id == sparseId, "sparse reference follows switching");
        File.WriteAllText(At("neutral.txt"), "[Name]\nName\n[Missing]\nFallback\n");
        File.WriteAllText(At("ja.txt"), "[Name]\n名前\n");
        Check(Build("""
            {"package":"game","namespace":"Demo","class":"Content","resources":[
              {"id":"Messages","group":"text","type":"wind.localization","source":"neutral.txt",
               "variants":[{"locale":"ja","source":"ja.txt","bundle":"jp"}]}]}
            """) == 0, "translation catalog");
        using var messages = new ResourceManager();
        messages.Register(new LocalizationLoader());
        messages.MountAssetCatalog("game", "game.catalog", files);
        using var strings = new Localization(messages);
        var table = new ResourceId("game", "Messages");
        strings.SetCulture("ja-JP", table);
        Check(strings.Translate("Name") == "名前" && strings.Translate("Missing") == "Fallback", "neutral key fallback");
        strings.SetCulture("en-US", table);
        Check(strings.Translate("Name") == "Name", "neutral table selection");
        Check(Build(manifest.Replace("\"ja\",\"source\"", "\"zh-hant\",\"source\"")) != 0, "reject duplicate variants");
    }
}
