using WindEngine.ResourcePacks;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WindEngine;
using WindEngine.Assets.Catalog;
using WindEngine.Assets.Storage;
using WindEngine.Build;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;
using WindEngine.Resources.Loaders;

internal static class ResourceBuildTests
{
    internal static void Profiles()
    {
        var folder = Directory.CreateTempSubdirectory();
        string At(string name) => Path.Combine(folder.FullName, name);
        const string manifest = """
            {
                "package":"demo", "namespace":"Demo", "class":"Game",
                "defaults":{"textureFormat":"rgba8888","maxTextureSize":8192},
                "profiles":{
                    "android":{"inherits":"mobile","rules":[{"group":"art","format":"rgba4444"}]},
                    "mobile":{"inherits":"small","textureFormat":"rgb565"},
                    "small":{"maxTextureSize":8,"rules":[{"match":"[.]tga$","type":"wind.image","oversize":"resize"}]}
                },
                "resources":[
                    {"id":"Hero","type":"wind.image","source":"hero.tga","group":"art",
                     "properties":{"format":"rgb565","colorSpace":"linear"},
                     "overrides":{"mobile":{"mipmaps":true,"format":"rgba4444"},"android":{"format":"rgba8888"}}},
                    {"id":"Logo","type":"wind.image","source":"icon.tga","group":"art"},
                    {"id":"Map","type":"wind.tiled-image","source":"hero.tga","group":"world","maxSize":8},
                    {"id":"File","type":"wind.binary","source":"main.dat","group":"config",
                     "overrides":{"small":{"source":"low.dat","properties":{"language":"en"}},"android":{"properties":{"version":2}}}}
                ],
                "atlases":[{"id":"UI","group":"ui","maxSize":8,"overrides":{"mobile":{"format":"rgba4444"}},
                    "images":[{"id":"Icon","source":"icon.tga","overrides":{"android":{"source":"alt.tga"}}}]}]
            }
            """;
        try
        {
            void ImageFile(string name, int width, int height)
            {
                var bytes = new byte[18 + width * height * 3];
                bytes[2] = 2;
                bytes[12] = (byte)width;
                bytes[13] = (byte)(width >> 8);
                bytes[14] = (byte)height;
                bytes[15] = (byte)(height >> 8);
                bytes[16] = 24;
                bytes[17] = 32;
                Array.Fill(bytes, (byte)120, 18, bytes.Length - 18);
                File.WriteAllBytes(At(name), bytes);
            }
            ImageFile("hero.tga", 17, 9);
            ImageFile("icon.tga", 3, 2);
            ImageFile("alt.tga", 4, 4);
            File.WriteAllText(At("main.dat"), "desktop");
            File.WriteAllText(At("low.dat"), "mobile");
            File.WriteAllText(At("test.json"), manifest);

            AssetCatalog Build(params string[] options)
            {
                string[] args = ["bundle", At("test.json"), At("game.catalog"), "--inputs", At("inputs"), "--code", At("Game.cs"), .. options];
                Check(WindEngine.Build.Program.Main(args) == 0, "Build failed");
                using var input = File.OpenRead(At("game.catalog"));
                return AssetMetadata.ReadCatalog(input);
            }
            string[] Entries() => Directory.GetFiles(At(".wind-cache"), "*.wcache", SearchOption.AllDirectories);
            var android = Build("--platform", "android");
            var hero = android.Resources.Single(r => r.Id == "Hero");
            Check(hero.Texture.Encoding == "rgba8888" && hero.Texture.Mips.Count == 4 && hero.Texture.Mips[0].Height == 5, "child format and inherited mips");
            Check(android.Resources.Single(r => r.Id == "Logo").Texture.Encoding == "rgba4444", "group rule");
            Check(android.Resources.Single(r => r.Id == "Map__tile0").Texture.Encoding == "rgb565", "parent default");
            Check(android.Resources.Single(r => r.Id == "UIPage0").Texture.Encoding == "rgba4444", "atlas override");
            Check(android.Resources.Single(r => r.Id == "Icon").Properties["width"] == "4", "atlas source");
            var file = android.Resources.Single(r => r.Id == "File");
            Check(file.Properties["language"] == "en" && file.Properties["version"] == "2" &&
                file.Blob == Convert.ToHexStringLower(SHA256.HashData("mobile"u8)), "inherited binary source and properties");
            Check(!File.ReadAllText(At("inputs")).Contains("main.dat"), "tracked inactive source");
            byte[] original = File.ReadAllBytes(At("game.catalog"));
            var timestamps = Entries().ToDictionary(path => path, File.GetLastWriteTimeUtc);
            Check(timestamps.Count == 5, "one cache entry per compiler input");
            Build("--profile", "mobile");
            Build("--profile", "android");
            Check(timestamps.All(pair => File.GetLastWriteTimeUtc(pair.Key) == pair.Value) &&
                original.SequenceEqual(File.ReadAllBytes(At("game.catalog"))), "cache reuse after profile switch");
            foreach (var path in timestamps.Keys) File.WriteAllBytes(path, [1, 2, 3]);
            Build("--profile", "android");
            Check(original.SequenceEqual(File.ReadAllBytes(At("game.catalog"))) &&
                timestamps.Keys.All(path => new FileInfo(path).Length > 3), "corrupt cache repair");
            Build("--profile", "android", "--no-cache");
            Check(original.SequenceEqual(File.ReadAllBytes(At("game.catalog"))), "uncached output");
            using (var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost())))
            using (var manager = new ResourceManager())
            {
                manager.Register(new ImageResourceLoader(render));
                manager.MountAssetCatalog("demo", "game.catalog", new LooseAssetStorage(folder.FullName));
                using var lease = manager.Get<Image>(new("demo", "Hero")).Load();
                Check(lease.Value.Width == 17 && lease.Value.Height == 9 && lease.Value.PixelWidth == 8 &&
                    lease.Value.PixelHeight == 5, "logical size after resize");
            }
            int before = Entries().Length;
            File.WriteAllText(At("low.dat"), "changed");
            var updated = Build("--profile", "android");
            Check(Entries().Length == before + 1 && updated.Resources.Single(r => r.Id == "File").Blob != file.Blob, "partial invalidation");
            ImageFile("wide.tga", 8192, 1);
            File.WriteAllText(At("test.json"), """
                {"package":"demo","namespace":"Demo","class":"Game","maxTextureSize":8192,
                 "resources":[{"id":"Wide","group":"art","type":"wind.image","mipmaps":true,"source":"wide.tga"}]}
                """);
            Check(Build().Resources.Single().Texture.Mips.Count == 14, "8192 mip chain");
            CheckImageLayouts(folder.FullName);
            CheckPlayerManifest(folder.FullName);
            CheckPluginInputs(folder.FullName);
            CheckCacheLimit(folder.FullName);
            ImageFile("square.tga", 512, 512);
            CheckWorkersAndBudgets(folder.FullName);
            CheckDiff(folder.FullName);
            CheckAudit(At("audit"));
            CheckSharedProfiles(folder.FullName);

            Reject(manifest, "missing", "Unknown resource profile");
            Reject(manifest.Replace("\"inherits\":\"small\"", "\"inherits\":\"android\""), "android", "cycle");
            Reject(manifest.Replace("\"inherits\":\"small\"", "\"inherits\":\"unknown\""), "android", "parent");
            Reject(manifest.Replace("\"maxTextureSize\":8,", "\"maxTextureSize\":7,"), "android", "power of two");
            Check(ResourceProfiles.Resolve(Encoding.UTF8.GetBytes(manifest), null, "windows").GetProperty("maxTextureSize").GetInt32() == 8192, "unknown platform fallback");
        }
        finally { folder.Delete(true); }
    }

    private static void CheckImageLayouts(string folder)
    {
        string At(string file) => Path.Combine(folder, file);
        const string manifest = """
            {"package":"demo","namespace":"Demo","class":"Layouts","maxTextureSize":8,"profiles":{"alt":{}},
             "userPacks":{"gameId":"layout.game","resourceApiVersion":1,"groups":["ui"],"additionalTypes":["wind.image"]},
             "resources":[{"id":"Hero","group":"ui","type":"wind.image","source":"hero.tga",
                 "logicalWidth":6,"logicalHeight":11,"cols":3,"offsetX":-2,"oversize":"resize",
                 "animInfo":{"type":"pingPong","frameDelay":5},"overrides":{"alt":{"animInfo":{"type":"none"}}}}],
             "atlases":[{"id":"Sheet","group":"ui","maxSize":8,"images":[
                 {"id":"Icon","source":"icon.tga","logicalWidth":10,"logicalHeight":4,"rows":2,"offsetY":3,
                  "animInfo":{"type":"once","frameMap":[1,0,1],"frameDelay":3,"perFrameDelay":[0,7],
                              "beginFrameTime":4,"endFrameTime":9},
                  "overrides":{"alt":{"animInfo":{"frameDelay":6}}}}]}]}
            """;
        int Build(string text, params string[] args)
        {
            File.WriteAllText(At("layout.json"), text);
            return WindEngine.Build.Program.Main(["bundle", At("layout.json"), At("layout.catalog"), .. args]);
        }
        Check(Build(manifest.Replace("\"logicalHeight\":11,", "")) != 0, "missing height");
        Check(Build(manifest.Replace("\"rows\":2", "\"rows\":0")) != 0, "invalid sprite grid");
        Check(Build(manifest.Replace("\"cols\":3", "\"invScale\":2")) != 0, "obsolete layout");
        Check(Build(manifest.Replace("\"offsetY\":3", "\"offsetY\":7")) == 0, "prime sprite layout cache");
        Check(Build(manifest.Replace("pingPong", "unknown")) != 0, "invalid animation type");
        Check(Build(manifest.Replace("frameDelay", "frameDealy")) != 0, "unknown animation field");
        Check(Build(manifest.Replace("[1,0,1]", "[1,0,2]")) != 0, "sprite frame outside grid");
        Check(Build(manifest.Replace("[0,7]", "[0,-1]")) != 0, "negative frame duration");
        Check(Build(manifest.Replace("[0,7]", "[1,2,3,4]")) != 0, "more timings than frames");
        Check(Build(manifest.Replace("\"frameDelay\":5", "\"frameDelay\":2147483647")) != 0, "duration overflow");
        Check(Build(manifest.Replace("wind.image", "wind.binary")) != 0, "animation on non-image");
        Check(Build(manifest.Replace("\"endFrameTime\":9", "\"endFrameTime\":7")) == 0, "prime animation cache");
        Check(Build(manifest, "--profile", "alt") == 0, "image and sprite profile overrides");
        var alternate = GameProfile.Parse(File.ReadAllText(At("layout.wprofile")));
        Check(alternate.Resources.Single(r => r.Id == "demo:Hero").AnimInfo is { Type: "none" } &&
            alternate.Resources.Single(r => r.Id == "demo:Icon").AnimInfo is { Type: "loop", FrameDelay: 6, FrameMap: null },
            "profile animation replaces the whole object");
        Check(Build(manifest) == 0, "explicit image layout");
        var profile = GameProfile.Parse(File.ReadAllText(At("layout.wprofile")));
        Check(profile.Resources.Single(r => r.Id == "demo:Hero") is { Width: 6, Height: 11, Cols: 3, OffsetX: -2 },
            "logical layout in public profile");
        Check(profile.Resources.Single(r => r.Id == "demo:Icon").AnimInfo is { EndFrameTime: 9, FrameMap: [1, 0, 1] },
            "animation-only change invalidates the sprite cache and reaches the profile");
        foreach (bool atlas in new[] { false, true })
        {
            using var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost()));
            using var manager = new ResourceManager();
            manager.Register(new ImageResourceLoader(render));
            manager.MountAssetCatalog("demo", "layout.catalog", new LooseAssetStorage(folder));
            using var hero = manager.Get<Image>(new("demo", "Hero")).Load();
            using var icon = manager.Get<Image>(new("demo", "Icon")).Load();
            Check(hero.Value is { Width: 6, Height: 11, PixelWidth: 8, PixelHeight: 5, NumCols: 3, Offset.X: -2 },
                "explicit layout takes priority over automatic resizing");
            Check(icon.Value is { Width: 10, Height: 4, PixelWidth: 3, PixelHeight: 2, NumRows: 2, Offset.Y: 3 },
                "atlas region has its own layout");
            Check(hero.Value.AnimInfo is { NumCels: 4, TotalAnimTime: 20 } && hero.Value.GetAnimCel(15) == 1 &&
                hero.Value.GetAnimCel(20) == 0 && hero.Value.GetAnimCelRect(10) == hero.Value.GetCelRect(2),
                "automatic ping-pong uses logical cells after resize");
            Check(icon.Value.AnimInfo is { TotalAnimTime: 20 } && icon.Value.GetAnimCel(3) == 1 &&
                icon.Value.GetAnimCel(4) == 0 && icon.Value.GetAnimCel(10) == 0 && icon.Value.GetAnimCel(11) == 1 &&
                icon.Value.GetAnimCel(25) == 1, "mapped sprite timings and hold last frame");
            var project = new PackManifest
            {
                Id = "skin", Name = "skin", GameId = profile.GameId,
                Resources = [new("Replacement", "wind.image", "alt.tga", "demo:Hero"),
                    new("Override", "wind.image", "alt.tga", "demo:Icon")
                        { AnimInfo = new() { FrameMap = [0, 1, 0], PerFrameDelay = [2, 3] } },
                    new("Private", "wind.image", "icon.tga", LogicalWidth: 8, LogicalHeight: 6, Rows: 3, OffsetX: 1)
                        { AnimInfo = new() { Type = "once", FrameDelay = 2 } }]
            };
            string path = At("skin" + project.Extension);
            project = PackManifest.Parse(project.ToJson());
            PackManifest Arrange()
            {
                if (!atlas) return project;
                return PackManifest.Parse((project with
                {
                    Resources = [new("Solo", "wind.image", "hero.tga") { Format = "rgb565", Oversize = "resize", MaxSize = 8, Mipmaps = true }],
                    Atlases = [
                        new("Actors", "actors", [PackSprite.FromAsset(project.Resources[0])], MaxSize: 8, Padding: 2),
                        new("Icons", "icons", project.Resources.Skip(1).Select(PackSprite.FromAsset).ToArray(), "rgba4444", 16, 1, true)]
                }).ToJson());
            }
            PlayerPackBuilder.Build(folder, Arrange(), profile, path);
            try { PlayerPackBuilder.Verify(path, alternate); throw new Exception("Accepted stale inherited animation."); }
            catch (InvalidDataException) { }
            using var packs = new ResourcePackManager(manager, profile, new() { AllowResourcePacks = true });
            using var next = packs.Prepare([path]);
            packs.Apply(next);
            using var replacement = packs.Current.Get<Image>(new("demo", "Hero")).Load();
            Check(replacement.Value is { Width: 6, Height: 11, PixelWidth: 4, PixelHeight: 4, NumCols: 3, Offset.X: -2 },
                "different physical size inherits target layout");
            Check(replacement.Value.GetAnimCel(15) == 1 && replacement.Value.AnimInfo != hero.Value.AnimInfo,
                "replacement inherits an independent animation");
            using var changed = packs.Current.Get<Image>(new("demo", "Icon")).Load();
            Check(changed.Value.AnimInfo is { TotalAnimTime: 6 } && changed.Value.GetAnimCel(2) == 1 &&
                changed.Value.GetAnimCel(5) == 0 && changed.Value.GetAnimCel(8) == 1, "replacement overrides the whole animation");
            using var added = packs.Current.GetExact<Image>(new("skin", "Private")).Load();
            Check(added.Value.GetAnimCel(7) == 2, "private image animation uses its own grid");
            if (atlas)
            {
                using var solo = packs.Current.GetExact<Image>(new("skin", "Solo")).Load();
                Check(solo.Value is { Width: 17, Height: 9, PixelWidth: 8, PixelHeight: 5 } &&
                    added.Value.SharesStorageWith(changed.Value) && !added.Value.SharesStorageWith(replacement.Value) &&
                    !added.Value.SharesStorageWith(solo.Value), "mixed standalone and independent atlas pages");
            }
            project.Resources[0] = project.Resources[0] with { AnimInfo = new() { Type = "none" } };
            string disabled = At("disabled" + project.Extension);
            PlayerPackBuilder.Build(folder, Arrange(), profile, disabled);
            using var noAnimation = new ResourcePackManager(manager, profile, new() { AllowResourcePacks = true });
            using var selection = noAnimation.Prepare([disabled]);
            noAnimation.Apply(selection);
            using var still = noAnimation.Current.Get<Image>(new("demo", "Hero")).Load();
            Check(still.Value.AnimInfo == null && still.Value.GetAnimCel(15) == 0, "replacement disables animation");
            project.Resources[0] = project.Resources[0] with { AnimInfo = new() { FrameMap = [3] } };
            try { Arrange().Validate(profile); throw new Exception("Invalid frame on inherited grid."); }
            catch (InvalidDataException) { }
            project.Resources[0] = project.Resources[0] with { AnimInfo = null, Cols = 2 };
            try { Arrange().Validate(profile); throw new Exception("Override changed frame grid."); }
            catch (InvalidDataException) { }
        }
    }

    private static void CheckPlayerManifest(string folder)
    {
        const string json = """
            {"id":"mix","gameId":"layout.game","name":"mixed","textureFormat":"rgba8888",
             "resources":[
                {"id":"Local","type":"wind.binary","source":"main.dat","properties":{"category":17}},
                {"id":"Photo","type":"wind.image","source":"hero.tga","maxSize":8,"oversize":"resize",
                 "format":"rgb565","mipmaps":true,"properties":{"colorSpace":"srgb"}}],
             "atlases":[
                {"id":"Tiles","group":"ui","maxSize":8,"padding":2,"format":"rgba4444","mipmaps":true,
                 "images":[{"id":"First","source":"alt.tga"},{"id":"Second","source":"alt.tga"}]},
                {"id":"Hud","group":"ui","images":[{"id":"Third","source":"icon.tga"}]}]}
            """;
        var profile = new GameProfile("layout.game", 1, [])
        {
            AdditionalTypes = ["wind.image", "wind.binary"],
            AllowedProperties = new() { ["wind.binary"] = ["category"] }
        };
        var project = PackManifest.Parse(json);
        string path = Path.Combine(folder, "mixed.wpack");
        PlayerPackBuilder.Build(folder, project, profile, path);
        using (var archive = new ContentArchive(path))
        using (var input = archive.OpenRead("assets.catalog"))
        {
            var catalog = AssetMetadata.ReadCatalog(input);
            AssetRecord Find(string name) => catalog.Resources.Single(a => a.Id == name);
            Check(Find("Photo").Texture is { Encoding: "rgb565", ColorSpace: "srgb", Mips.Count: 4 } &&
                Find("Local").Properties["category"] == "17", "typed image settings and allowed scalar properties");
            Check(Find("TilesPage0").Texture is { Encoding: "rgba4444", Mips.Count: 4 } &&
                Find("TilesPage1").Texture.Encoding == "rgba4444" && Find("HudPage0").Texture.Encoding == "rgba8888",
                "atlas-specific settings, page splitting and root defaults");
        }
        void Reject(string text)
        {
            try { PackManifest.Parse(text).Validate(profile); }
            catch (InvalidDataException) { return; }
            catch (JsonException) { return; }
            throw new Exception("Unexpectedly accepted " + text);
        }
        Reject(json.Replace("category", "manifest"));
        Reject(json.Replace("First", "Photo"));
        Reject(json.Replace("First", "TilesPage0"));
        Reject(json.Replace("Third", "First"));
        Reject(json.Replace("icon.tga", "../icon.tga"));
        Reject(json.Replace("resources", "assets"));
        Reject(json.Replace("resources", "useAtlas"));
        Reject(json.Replace("srgb", "unknown"));
        try
        {
            PlayerPackBuilder.Build(folder, project, profile, path, limits: new(MaxAssets: 4));
            throw new Exception("Sprites bypassed the asset limit.");
        }
        catch (InvalidDataException) { }
    }

    private static void CheckWorkersAndBudgets(string folder)
    {
        string At(string name) => Path.Combine(folder, name);
        string manifest = At("jobs.json"), report = At("jobs.report.json"), catalog = At("jobs.catalog");
        const string json = """
            {
                "package":"demo","namespace":"Demo","class":"Jobs",
                "bundles":{"startup":["home"],"rules":[{"match":"^.+$","name":"$0"}]},
                "defaults":{"textureBudget":{"totalMiB":4,"startupMiB":2,"groupsMiB":{"home":2}}},
                "profiles":{
                    "mobile":{"textureBudget":{"groupsMiB":{"home":1}}},
                    "android":{"inherits":"mobile","textureBudget":{"startupMiB":1}}
                },
                "resources":[
                    {"id":"Backdrop","source":"square.tga","type":"wind.image","group":"home"},
                    {"id":"Clone","source":"square.tga","type":"wind.image","group":"home"},
                    {"id":"Poster","source":"square.tga","type":"wind.image","group":"gallery","format":"rgba4444",
                     "mipmaps":true,"overrides":{"mobile":{"source":"alt.tga"}}},
                    {"id":"Config","source":"main.dat","type":"wind.binary","group":"home"},
                    {"id":"Map","source":"hero.tga","type":"wind.tiled-image","group":"world","maxSize":8}
                ],
                "atlases":[{"id":"UI","group":"ui","images":[
                    {"id":"Icon","source":"icon.tga"},{"id":"Badge","source":"alt.tga"}]}]
            }
            """;
        File.WriteAllText(manifest, json);
        int Run(params string[] args) => WindEngine.Build.Program.Main(args);
        string[] build = ["bundle", manifest, catalog, "--code", At("Jobs.cs"), "--inputs", At("job.inputs")];
        string[] cached = [.. build, "--report", report, "--cache", At("jobs-cache")];
        string[] Snapshot() => new[] { catalog, catalog + ".files", At("Jobs.cs"), At("job.inputs"), At("job.inputs.sha256") }
            .Concat(File.ReadAllLines(catalog + ".files").Select(At))
            .Select(path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))).ToArray();
        Check(Run([.. build, "--no-cache"]) == 0, "serial build with budget");
        var original = Snapshot();
        Check(Run([.. cached, "--jobs", "4", "--build-memory-mib", "8"]) == 0 &&
            Snapshot().SequenceEqual(original), "parallel cold output under a memory limit");
        File.Copy(report, At("cold.json"));
        using var cold = JsonDocument.Parse(File.ReadAllBytes(report));
        var compilation = cold.RootElement[0].GetProperty("compilation");
        Check(compilation.GetProperty("memoryWaits").GetInt32() >= 2 &&
            compilation.GetProperty("peakReservedBytes").GetInt64() <= 8L << 20 &&
            compilation.GetProperty("peakInFlight").GetInt32() < 4 &&
            compilation.GetProperty("largestJobId").GetString() == "Poster", "bounded queue includes pending results");
        Check(Run([.. cached, "--jobs", "2"]) == 0 && Snapshot().SequenceEqual(original), "parallel cached output");
        using var warm = JsonDocument.Parse(File.ReadAllBytes(report));
        var result = warm.RootElement[0];
        Check(result.GetProperty("hits").GetInt32() == 6 && result.GetProperty("misses").GetInt32() == 0, "parallel cache stats");
        Check(Run("diff", At("cold.json"), report, "--report", At("same.json")) == 0, "cache diff");
        using var same = JsonDocument.Parse(File.ReadAllBytes(At("same.json")));
        Check(same.RootElement[0].GetProperty("status").GetString() == "unchanged" &&
            same.RootElement[0].GetProperty("newBundleBytes").GetInt64() == 0, "cache and job settings are not content");
        Check(Run([.. cached, "--jobs", "3", "--build-memory-mib", "1"]) == 1 && Snapshot().SequenceEqual(original),
            "oversized warm job was admitted");
        Check(Run([.. build, "--build-memory-mib", "0"]) == 1, "invalid build memory limit");
        var memory = result.GetProperty("textureMemory");
        var groups = memory.GetProperty("groups");
        Check(memory.GetProperty("startup").GetProperty("estimatedBytes").GetInt64() == 2L << 20 &&
            !memory.GetProperty("exceeded").GetBoolean(), "independent IDs sharing a blob and inclusive budget");
        Check(groups.GetProperty("gallery").GetProperty("estimatedBytes").GetInt64() == 699050 &&
            groups.GetProperty("gallery").GetProperty("rgba8Bytes").GetInt64() == 1398100 &&
            groups.GetProperty("ui").GetProperty("count").GetInt32() == 1 &&
            groups.GetProperty("world").GetProperty("count").GetInt32() == 6, "physical mips, atlas and tile pages");
        Check(Run([.. cached, "--profile", "android", "--jobs", "3"]) == 1 && Snapshot().SequenceEqual(original),
            "over-budget output replaced a good build");
        using var rejected = JsonDocument.Parse(File.ReadAllBytes(report));
        var failed = rejected.RootElement[0].GetProperty("textureMemory");
        Check(failed.GetProperty("groups").GetProperty("home").GetProperty("overBudgetBytes").GetInt64() == 1L << 20 &&
            failed.GetProperty("startup").GetProperty("overBudgetBytes").GetInt64() == 1L << 20 &&
            failed.GetProperty("total").GetProperty("budgetBytes").GetInt64() == 4L << 20, "inherited group and startup budgets");
        Check(Run([.. build, "--texture-budget-mib", "1"]) == 1 && Snapshot().SequenceEqual(original), "CLI budget");
        Check(Run("validate", manifest, "--all-profiles", "--report", report, "--jobs", "3") == 1, "validate over budget");
        using var all = JsonDocument.Parse(File.ReadAllBytes(report));
        Check(all.RootElement.GetArrayLength() == 3, "retain over-budget profile reports");
        Check(Run([.. build, "--jobs", "0"]) != 0, "invalid job count");
        Reject(json.Replace("\"totalMiB\":4", "\"totalMiB\":0"), "mobile", "positive integer");
        File.WriteAllText(manifest, json.Replace("\"format\":\"rgba4444\"", "\"format\":\"bad\""));
        Check(Run([.. cached, "--jobs", "4"]) == 1 && Snapshot().SequenceEqual(original) &&
            Directory.GetFiles(At("jobs-cache"), "*.tmp", SearchOption.AllDirectories).Length == 0, "parallel failure cleanup");
        CheckStartupEstimate();
    }

    private static void CheckDiff(string folder)
    {
        string At(string name) => Path.Combine(folder, name);
        int Run(params string[] args) => WindEngine.Build.Program.Main(args);
        string manifest = At("compare.json"), first = At("first.json"), second = At("second.json"), delta = At("diff.json");
        const string json = """
            {"package":"game","compress":false,"profiles":{"mobile":{},"old":{}},
             "resources":[
                {"id":"Data","type":"wind.binary","group":"data","source":"same.dat"},
                {"id":"Image","type":"wind.image","group":"ui","source":"alt.tga","format":"rgba8888"},
                {"id":"Gone","type":"wind.binary","group":"data","source":"main.dat"}
             ]}
            """;
        File.WriteAllText(manifest, json);
        File.WriteAllBytes(At("same.dat"), [1, 2, 3, 4]);
        Check(Run("validate", manifest, "--all-profiles", "--report", first) == 0, "diff baseline");
        File.WriteAllBytes(At("same.dat"), [1, 2, 3, 5]);
        File.WriteAllText(manifest, json.Replace("rgba8888", "rgba4444").Replace("Gone", "New")
            .Replace("\"old\"", "\"new\""));
        Check(Run("validate", manifest, "--all-profiles", "--report", second) == 0 &&
            Run("diff", first, second, "--report", delta) == 0, "multi-profile diff");
        using var comparison = JsonDocument.Parse(File.ReadAllBytes(delta));
        var entries = comparison.RootElement.EnumerateArray().ToArray();
        Check(entries.Length == 4 && entries.Count(e => e.GetProperty("status").GetString() == "changed") == 2 &&
            entries.Any(e => e.GetProperty("status").GetString() == "removed") &&
            entries.Any(e => e.GetProperty("status").GetString() == "added"), "profile alignment");
        var changes = entries.Single(e => e.GetProperty("beforeProfiles").ValueKind == JsonValueKind.Array &&
            e.GetProperty("beforeProfiles").GetArrayLength() == 0);
        var resources = changes.GetProperty("resources").EnumerateArray().ToDictionary(r => r.GetProperty("id").GetString());
        Check(resources["Data"].GetProperty("reasons").Deserialize<string[]>().SequenceEqual(["content"]) &&
            resources["Image"].GetProperty("reasons").Deserialize<string[]>().Contains("encoding") &&
            resources["Gone"].GetProperty("status").GetString() == "removed" &&
            resources["New"].GetProperty("status").GetString() == "added" &&
            changes.GetProperty("textureBytes").GetProperty("delta").GetInt64() == -32 &&
            changes.GetProperty("newBundleBytes").GetInt64() > 0, "equal-length payload, encoding and ID changes");
        byte[] original = File.ReadAllBytes(first);
        Check(Run("diff", first, second, "--report", first) == 1 && File.ReadAllBytes(first).SequenceEqual(original),
            "diff overwrote its input");

        File.WriteAllText(manifest, """
            {"package":"game","resources":[{"id":"Large","type":"wind.image","group":"ui",
              "source":"square.tga","oversize":"resize","maxSize":16}]}
            """);
        Check(Run("validate", manifest, "--build-memory-mib", "1") == 1, "resize must reserve unscaled source pixels");
        File.WriteAllText(manifest, """
            {"package":"game","resources":[],"atlases":[{"id":"UI","group":"ui","images":[
              {"id":"Big","source":"square.tga"},{"id":"Copy","source":"square.tga"}]}]}
            """);
        Check(Run("validate", manifest, "--build-memory-mib", "1") == 1 &&
            Run("validate", manifest, "--build-memory-mib", "32") == 0, "atlas planning respects decoded sprites");
    }

    private static void CheckStartupEstimate()
    {
        using var root = JsonDocument.Parse("""
            {"package":"demo","bundles":{"startup":["home"],"rules":[{"match":"^.+$","name":"$0"}]}}
            """);
        using var builder = new AssetBundleBuilder(root.RootElement);
        builder.Add(new("Title", "home", "wind.binary", 1, new byte[8], Dependencies: ["demo:Style", "external:Sound"]));
        builder.Add(new("Style", "styles", "wind.binary", 1, new byte[8], Dependencies: ["Tile"]));
        builder.Add(new("Tile", "textures", "wind.image", 1, new byte[32])
        {
            Image = new("uastc", "opaque", "linear", [new(16,16,0,32,0)])
        });
        var startup = TextureMemoryReport.Analyze(root.RootElement, builder, null).Startup;
        Check(startup.BasisCount == 1 && startup.EstimatedBytes == 1024, "startup dependency closure and Basis estimate");
    }

    private static void CheckAudit(string directory)
    {
        string At(string name) => Path.Combine(directory, name);
        using var main = JsonDocument.Parse("""{"package":"game","imports":["art:Portrait"]}""");
        using var art = JsonDocument.Parse("""
            {"package":"art","bundles":{"startup":["home"],"rules":[{"match":"^.+$","name":"$0"}]}}
            """);
        using (var builder = new AssetBundleBuilder(main.RootElement))
        {
            builder.Add(new("Title", "boot", "wind.binary", 1, new byte[] { 17 }, Dependencies: ["art:Portrait"]));
            builder.Write(At("game.catalog"));
        }
        string[] args = ["audit", directory, "--report", At("report.json")];
        Check(WindEngine.Build.Program.Main(args) != 0, "audit detected missing imported package");
        using (var builder = new AssetBundleBuilder(art.RootElement))
        {
            builder.Add(new("Data", "home", "wind.binary", 1, new byte[] { 17 }));
            builder.Add(new("Portrait", "characters", "wind.image", 1, new byte[64])
            {
                Image = new("rgba8888", "opaque", "linear", [new(4,4,0,64,16)])
            });
            builder.Add(new("Other", "optional", "wind.image", 1, new byte[16])
            {
                Image = new("rgba8888", "opaque", "linear", [new(2,2,0,16,8)])
            });
            builder.Write(At("art.catalog"));
        }
        Check(WindEngine.Build.Program.Main(args) == 0, "audit packages");
        using var report = JsonDocument.Parse(File.ReadAllBytes(At("report.json")));
        var result = report.RootElement;
        Check(result.GetProperty("textureMemory").GetProperty("startup").GetProperty("estimatedBytes").GetInt32() == 64 &&
            result.GetProperty("textureMemory").GetProperty("total").GetProperty("estimatedBytes").GetInt32() == 80,
            "startup imported texture, optional excluded");
        Check(result.GetProperty("imports")[0].GetProperty("to").GetString() == "art:Portrait" &&
            !result.GetProperty("noIncomingReferences").Deserialize<string[]>().Contains("art:Portrait") &&
            result.GetProperty("duplicatePayloads").GetArrayLength() == 1, "dependencies and repeated payloads");
        string file = Directory.GetFiles(directory, "*.bundle").First();
        byte[] bytes = File.ReadAllBytes(file);
        bytes[^1] ^= 1;
        File.WriteAllBytes(file, bytes);
        Check(WindEngine.Build.Program.Main(args) != 0, "audit accepted altered bundle");
    }

    private static void CheckCacheLimit(string folder)
    {
        string path = Path.Combine(folder, "limited");
        string manifest = Path.Combine(folder, "large.json");
        string data = Path.Combine(folder, "large.dat");
        string catalog = Path.Combine(folder, "large.catalog");
        File.WriteAllText(manifest, """
            {"package":"demo","resources":[{"id":"Config","type":"wind.binary","source":"large.dat","group":"data"}]}
            """);
        string[] args = ["bundle", manifest, catalog, "--cache", path, "--cache-limit-mib", "1"];
        var bytes = new byte[700_000];
        File.WriteAllBytes(data, bytes);
        Check(WindEngine.Build.Program.Main(args) == 0, "limited cache");
        string first = Directory.GetFiles(path, "*.wcache", SearchOption.AllDirectories).Single();
        File.SetLastWriteTimeUtc(first, DateTime.UtcNow.AddHours(-1));
        string other = Path.Combine(path, "ab", "ab" + new string('0', 62) + ".wcache");
        Directory.CreateDirectory(Path.GetDirectoryName(other));
        File.WriteAllBytes(other, new byte[128]);
        File.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddHours(-2));
        bytes[0] = 1;
        File.WriteAllBytes(data, bytes);
        Check(WindEngine.Build.Program.Main(args) == 0 && !File.Exists(first) && File.Exists(other) &&
            Directory.GetFiles(path, "*.wcache", SearchOption.AllDirectories).Length == 2, "cache eviction scope");
    }

    private static void CheckSharedProfiles(string folder)
    {
        string At(string name) => Path.Combine(folder, name);
        string manifest = At("profiles.json"), code = At("Profiles.g.cs"), report = At("report.json");
        File.WriteAllText(At("wind.profiles.json"), """
            {
                "defaults":{"maxTextureSize":32, "textureFormat":"rgba8888"},
                "presets":{"portrait":{"format":"rgb565","oversize":"resize"}},
                "rules":[{"type":"wind.image","preset":"portrait"}],
                "profiles":{
                    "mobile":{"maxTextureSize":8,"presets":{"portrait":{"mipmaps":true}}},
                    "android":{"inherits":"mobile"}
                }
            }
            """);
        const string json = """
            {
                "package":"demo","namespace":"Demo","class":"Game","maxTextureSize":16,
                "profiles":{"android":{"presets":{"portrait":{"format":"rgba4444"}}}},
                "resources":[{"id":"Hero","source":"hero.tga","group":"player","type":"wind.image"}],
                "atlases":[{"id":"UI","group":"ui","images":[
                    {"id":"Icon","source":"alt.tga"},{"id":"Hidden","source":"alt.tga","generateCode":false}]}]
            }
            """;
        File.WriteAllText(manifest, json);
        int Run(params string[] args) => WindEngine.Build.Program.Main(args);
        string[] build = ["bundle", manifest, At("profiles.catalog"), "--code", code, "--report", report];
        Check(Run(build) == 0, "shared profiles");
        string api = File.ReadAllText(code);
        Check(!api.Contains("UIPage") && !api.Contains("Hidden") && api.Contains("@Icon"), "public sprite API");
        Check(Run([.. build, "--profile", "android"]) == 0 && api == File.ReadAllText(code), "stable API after repack");
        Check(Run("inspect", manifest, "--profile", "android", "--cache", At(".wind-cache"), "--report", report) == 0, "inspect");
        using var result = JsonDocument.Parse(File.ReadAllBytes(report));
        var selected = result.RootElement[0];
        var hero = selected.GetProperty("resources").EnumerateArray().Single(item => item.GetProperty("id").GetString() == "Hero");
        Check(selected.GetProperty("profiles").Deserialize<string[]>().SequenceEqual(["mobile", "android"]) &&
            hero.GetProperty("encoding").GetString() == "rgba4444" && hero.GetProperty("width").GetInt32() == 8 &&
            hero.GetProperty("logicalWidth").GetInt32() == 17 && hero.GetProperty("mipCount").GetInt32() == 4 &&
            hero.GetProperty("cache").GetString() == "hit" &&
            hero.GetProperty("applied").Deserialize<string[]>().Contains("preset portrait"), "resolved preset and encoding");
        Check(Run("explain", manifest, "Icon", "--platform", "android") == 0 &&
            Run("explain", manifest, "Missing") != 0, "explain ID");
        Check(Run("validate", manifest, "--all-profiles", "--report", report) == 0, "all profiles");
        using var all = JsonDocument.Parse(File.ReadAllBytes(report));
        Check(all.RootElement.GetArrayLength() == 3 && all.RootElement[0].GetProperty("maxTextureSize").GetInt32() == 16 &&
            all.RootElement[0].GetProperty("resources").GetArrayLength() == 4 &&
            all.RootElement[2].GetProperty("resources").GetArrayLength() == 5, "default and platform page counts");
        File.WriteAllText(manifest, json.Replace("\"hero.tga\"", """
            "hero.tga","overrides":{"android":{"source":"missing.tga"}}
            """));
        Check(Run("validate", manifest) == 0 && Run("validate", manifest, "--all-profiles") != 0, "inactive missing file");
        File.WriteAllText(manifest, json.Replace("\"hero.tga\"", "\"hero.tga\",\"preset\":\"missing\""));
        Check(Run("validate", manifest) != 0, "missing preset");

        File.WriteAllText(manifest, json.Replace("\"profiles\":", """
            "textureBudget":{"groupsMiB":{"uii":1}},"profiles":
            """));
        Check(Run("validate", manifest) != 0, "local texture budget typo");
        File.WriteAllText(manifest, json);
        Check(Run("validate", manifest, "--strict", "--platform", "android") == 0 &&
            Run("validate", manifest, "--strict", "--platform", "androd") != 0, "strict platform selection");
        File.WriteAllText(manifest, json.Replace("hero.tga", "alt.tga"));
        File.WriteAllText(At("wind.profiles.json"), """
            {"textureBudget":{"groupsMiB":{"elsewhere":1}},"profiles":{"mobile":{}}}
            """);
        Check(Run("validate", manifest) == 0 && Run("validate", manifest, "--strict") != 0,
            "shared budget group validation");
        File.WriteAllText(At("wind.profiles.json"), """
            {"rules":[{"group":"no-match","mipmaps":true}]}
            """);
        Check(Run("validate", manifest, "--strict") != 0, "unmatched strict rule");
    }

    private static void CheckPluginInputs(string folder)
    {
        ResourceBuildInput input = new("Config", "data", Path.Combine(folder, "main.dat"), new Dictionary<string, string>());
        var compiler = new SidecarCompiler();
        byte[] Build()
        {
            var cache = new ResourceBuildCache(Path.Combine(folder, "plugins"), "rgba8888", 4096);
            return cache.Compile(input, compiler).Single().Data.ToArray();
        }
        string file = Path.Combine(folder, "sidecar.dat");
        File.WriteAllBytes(file, [1]);
        DateTime timestamp = File.GetLastWriteTimeUtc(file);
        Check(Build()[0] == 1 && Build()[0] == 1 && compiler.Calls == 1, "plugin hit");
        File.WriteAllBytes(file, [2]);
        File.SetLastWriteTimeUtc(file, timestamp);
        Check(Build()[0] == 2 && compiler.Calls == 2, "plugin sidecar content invalidation");
    }

    private sealed class SidecarCompiler : IResourceCompiler, IResourceBuildInputs
    {
        internal int Calls { get; private set; }
        public string Type => "test.sidecar";
        public int FormatVersion => 1;
        public string CSharpType => "global::WindEngine.Resources.BinaryResource";
        public IEnumerable<string> GetAdditionalInputs(ResourceBuildInput input) => ["sidecar.dat"];

        public CompiledResource Compile(ResourceBuildInput input)
        {
            Calls++;
            string path = Path.Combine(Path.GetDirectoryName(input.SourceFile), "sidecar.dat");
            return new(input.Id, input.Group, Type, FormatVersion, File.ReadAllBytes(path));
        }
    }

    private static void Reject(string json, string name, string error)
    {
        try { ResourceProfiles.Resolve(Encoding.UTF8.GetBytes(json), name, null); }
        catch (InvalidDataException e) when (e.Message.Contains(error)) { return; }
        throw new Exception($"Expected {error}");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }
}
