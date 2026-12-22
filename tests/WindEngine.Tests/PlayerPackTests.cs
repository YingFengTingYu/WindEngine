using System.Text;
using WindEngine.Build;
using WindEngine.ResourcePacks;
using WindEngine.Resources;
using WindEngine.Resources.Loaders;

internal static class PlayerPackTests
{
    private static void Check(bool ok)
    {
        if (!ok)
        {
            throw new Exception("Player pack contract failed.");
        }
    }

    private static void Reject<T>(Action test) where T : Exception
    {
        try { test(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}");
    }

    private sealed record Style(BinaryResource Font);
    private sealed class StyleLoader : IResourceLoader<Style>
    {
        public string Type => "test.style";
        public int FormatVersion => 1;
        public Style Load(ResourceLoadContext context, ResourcePayload payload)
        {
            var font = context.Require<BinaryResource>(Encoding.UTF8.GetString(payload.Bytes.Span));
            if (font.Bytes.Span[0] == 9)
            {
                throw new InvalidDataException("Rejected candidate.");
            }

            return new(font);
        }
    }

    private static readonly ResourceId Target = new("game", "Main");
    private static readonly ResourceId Body = new("game", "Body");
    private static ResourceManager Base()
    {
        ResourceManager manager = new();
        manager.Register(new BinaryResourceLoader());
        manager.Register(new StyleLoader());
        manager.Mount(new TestCatalog("game", [
            new("Main","fonts","wind.binary",1,new byte[]{1}),
            new("Body","ui","test.style",1,"Main"u8.ToArray(),Dependencies:["Main"]),
            new("Exact","ui","test.style",1,"game:Main"u8.ToArray(),Dependencies:["game:Main"])
        ]).Open());
        return manager;
    }

    public static void Views()
    {
        using var root = Base();
        var skin = new ResourceId("skin", "Main");
        ResourceView View(byte n) => root.CreateView(
            [new TestCatalog("skin", [new("Main", "fonts", "wind.binary", 1, new byte[] { n })]).Open()],
            new Dictionary<ResourceId, ResourceId> { [Target] = skin });
        using var bindings = new ResourceBindings(View(2));
        using var direct = bindings.Bind<BinaryResource>(Target);
        using var nested = bindings.Bind<Style>(Body);
        using var original = root.Get<Style>(Body).Load();
        using var held = bindings.Current.Get<Style>(Body).Load();
        using var exact = bindings.Current.Get<Style>(new("game", "Exact")).Load();
        Check(exact.Value.Font.Bytes.Span[0] == 1 && original.Value.Font.Bytes.Span[0] == 1);
        Check(ReferenceEquals(exact.Value.Font, original.Value.Font));
        Check(nested.Value.Font == direct.Value && direct.Value.Bytes.Span[0] == 2);
        using (var invalid = View(9))
        {
            Reject<InvalidDataException>(() => bindings.Apply(invalid));
            Check(nested.Value == held.Value && direct.Value.Bytes.Span[0] == 2);
        }
        var future = View(3);
        using (var preload = future.Get<Style>(Body).BeginPreload())
        {
            while (!preload.Advance(TimeSpan.FromMilliseconds(5))) { }
            Check(future.CaptureResidency("skin").Single().IsLoaded);
            Check(!future.CaptureResidency("game").Single(r => r.Id == Target).IsLoaded);
            bindings.Apply(future);
        }
        Check(nested.Value.Font.Bytes.Span[0] == 3 && held.Value.Font.Bytes.Span[0] == 2);
        Reject<InvalidOperationException>(() => root.Unmount("game"));
        bindings.Apply(root.CreateView());
        Check(direct.Value.Bytes.Span[0] == 1);
    }

    private sealed class Life(Action stop) : IDisposable
    {
        public void Dispose() => stop();
    }

    public static void Archives()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var profile = new GameProfile("example.game", 1, [new("game:Main", "wind.binary")])
            { AdditionalTypes = ["wind.binary"] };
            string FileAt(string path) => Path.Combine(temp.FullName, path);
            string Build(string id, byte value, bool mod = false)
            {
                File.WriteAllBytes(FileAt("source.bin"), [value]);
                File.WriteAllText(FileAt("main.lua"), "return 3");
                PackManifest project = new()
                {
                    Id = id,
                    Name = id,
                    GameId = profile.GameId,
                    Code = mod ? ["main.lua"] : [],
                    Resources = [new("Local", "wind.binary", "source.bin", mod ? null : "game:Main")],
                    Dependencies = mod ? [new("blue", "1.0.0")] : []
                };
                string file = FileAt(id + project.Extension);
                PlayerPackBuilder.Build(temp.FullName, project, profile, file);
                return file;
            }
            string blue = Build("blue", 2), red = Build("red", 3), mod = Build("a.mod", 4, true);
            using var root = Base();
            using (var locked = new ResourcePackManager(root, profile, new()))
            {
                Reject<InvalidDataException>(() => locked.Prepare([blue]));
            }

            using (var game = new ResourcePackManager(root, profile, new() { AllowResourcePacks = true }))
            {
                Reject<InvalidDataException>(() => game.Prepare([mod]));
                using var first = game.Prepare([blue]);
                game.Apply(first);
                using var second = game.Prepare([]);
                Reject<InvalidOperationException>(() => game.Apply(second));
            }
            bool fail = false;
            int active = 0;
            var options = new PackOptions
            {
                AllowResourcePacks = true,
                AllowHotSwap = true,
                AllowModPrivateAssets = true,
                StartMod = data =>
                {
                    Check(data.Entry == "main.lua" && data.Files.Count == 1);
                    using var privateFile = data.Get<BinaryResource>("Local").Load();
                    Check(privateFile.Value.Bytes.Span[0] == 4);
                    using var imported = data.Get<BinaryResource>("blue:Local").Load();
                    Check(imported.Value.Bytes.Span[0] == 2);
                    Reject<InvalidDataException>(() => data.Get<BinaryResource>("game:Main"));
                    if (fail)
                    {
                        throw new InvalidDataException("Failed guest.");
                    }

                    active++;
                    return new Life(() => active--);
                }
            };
            using var packs = new ResourcePackManager(root, profile, options);
            Reject<InvalidDataException>(() => packs.Prepare([mod]));
            Reject<InvalidDataException>(() => packs.Prepare([red, red]));
            using var handle = packs.Bind<BinaryResource>(Target);
            void Apply(params string[] files)
            {
                using var next = packs.PrepareAsync(files).GetAwaiter().GetResult();
                packs.Apply(next);
            }
            Apply(red, blue, mod);
            Check(active == 1 && handle.Value.Bytes.Span[0] == 3);
            Check(packs.GetOverrideChain(Target).Select(x => x.Package).SequenceEqual(["red", "blue", "game"]));
            fail = true;
            Reject<InvalidDataException>(() => Apply(blue, mod));
            Check(active == 1 && handle.Value.Bytes.Span[0] == 3);
            using var old = packs.Current.Get<BinaryResource>(Target).Load();
            Apply(blue, red);
            Check(active == 0 && handle.Value.Bytes.Span[0] == 2);
            Build("blue", 5);
            Apply(blue);
            Check(handle.Value.Bytes.Span[0] == 5 && old.Value.Bytes.Span[0] == 3);
            byte[] bytes = File.ReadAllBytes(blue);
            bytes[10] ^= 1;
            File.WriteAllBytes(FileAt("broken.wpack"), bytes);
            Reject<InvalidDataException>(() => Apply(FileAt("broken.wpack")));
            Check(handle.Value.Bytes.Span[0] == 5);
            Apply();
            Check(handle.Value.Bytes.Span[0] == 1);
            Reject<InvalidDataException>(() => PackManifest.CheckPath("../escape"));
            Reject<InvalidDataException>(() => PlayerPackBuilder.Verify(red, profile with { Resources = [] }));
            File.Copy(mod, FileAt("disguised.wpack"));
            Reject<InvalidDataException>(() => Apply(FileAt("disguised.wpack")));
        }
        finally { temp.Delete(true); }
    }

    public static void Profiles()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            string FileAt(string path) => Path.Combine(temp.FullName, path);
            File.WriteAllText(FileAt("data"), "test");
            File.WriteAllText(FileAt("manifest.json"), """
                {"package":"game","namespace":"Demo","class":"GameAssets",
                 "userPacks":{"gameId":"example.game","resourceApiVersion":1,"groups":["ui"]},
                 "resources":[
                     {"id":"Logo","group":"ui","type":"wind.binary","source":"data"},
                     {"id":"Secret","group":"ui","type":"wind.binary","source":"data","overridable":false},
                     {"id":"Rules","group":"private","type":"wind.binary","source":"data"}
                 ]}
                """);
            Check(WindEngine.Build.Program.Main(["bundle", FileAt("manifest.json"), FileAt("game.catalog"), "--code", FileAt("GameAssets.g.cs")]) == 0);
            var profile = GameProfile.Parse(File.ReadAllText(FileAt("game.wprofile")));
            Check(profile.Resources.Single().Id == "game:Logo" && File.ReadAllText(FileAt("GameAssets.g.cs")).Contains("GameAssetsPackProfile"));
        }
        finally { temp.Delete(true); }
    }
}
