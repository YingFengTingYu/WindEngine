using System.Text;
using WindEngine.Build;
using WindEngine.Mod;
using WindEngine.Mod.Lua;
using WindEngine.Resources;
using WindEngine.Resources.Loaders;
using WindEngine.ResourcePacks;

[assembly: ModHookExport("score.award.v1", "System.Int32", ["System.Int32"])]

internal static class PackRoundTrip
{
    private sealed class Game : IResourcePackage
    {
        public string Name => "island";
        public IReadOnlyList<ResourceDescriptor> Descriptors { get; } =
            [new(new("island", "Crystal"), "wind.image", 1, "Icons", "Crystal")];
        public ResourcePayload Acquire(ResourceDescriptor descriptor, ResourcePayloadUsage usage) => new(new byte[] { 0 });
        public void Dispose() { }
    }

    // Read the uncompressed pixels without creating a window or GPU context.
    private sealed class Pixels : IResourceLoader<BinaryResource>
    {
        public string Type => "wind.image";
        public int FormatVersion => 1;
        public BinaryResource Load(ResourceLoadContext context, ResourcePayload payload) => new(payload.Bytes);
    }

    public static void Run()
    {
        string source = Path.Combine(AppContext.BaseDirectory, "Examples");
        var profile = GameProfile.Parse(File.ReadAllText(Path.Combine(source, "Island.wprofile")));
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            string Build(string name)
            {
                string dir = Path.Combine(source, name);
                var project = PackManifest.Parse(File.ReadAllText(Path.Combine(dir, "pack.json")));
                string path = Path.Combine(temp.FullName, name + project.Extension);
                PlayerPackBuilder.Build(dir, project, profile, path);
                return path;
            }

            string crystal = Build("Crystal"), glow = Build("Glow");
            string folder = Path.Combine(source, "Crystal");
            var project = PackManifest.Parse(File.ReadAllText(Path.Combine(folder, "pack.json")));
            var atlas = project with
            {
                Resources = [],
                Atlases = [new("CrystalAtlas", "icons", project.Resources.Select(PackSprite.FromAsset).ToArray())]
            };
            string packed = Path.Combine(temp.FullName, "sprites.wpack");
            PlayerPackBuilder.Build(folder, atlas, profile, packed);
            if (PlayerPackBuilder.Verify(packed, profile).Atlases.Single().Id != "CrystalAtlas")
            {
                throw new Exception("Atlas metadata missing.");
            }

            using var root = new ResourceManager();
            root.Register(new BinaryResourceLoader());
            root.Register(new Pixels());
            root.Mount(new Game());
            var gameplay = typeof(PackRoundTrip).Assembly;
            using var packs = new ResourcePackManager(root, profile, new PackOptions
            {
                AllowResourcePacks = true,
                AllowHotSwap = true,
                AllowModPrivateAssets = true,
                StartMod = mod =>
                {
                    using var data = mod.Get<BinaryResource>("Bonus").Load();
                    int amount = int.Parse(Encoding.UTF8.GetString(data.Value.Bytes.Span));
                    var session = new ModSession(gameplay)
                    {
                        GameApi = (_, name, _) => name == "score.bonus" ? amount : throw new InvalidOperationException()
                    };
                    try { session.Reload(new LuaModBackend(), new ModPackage(mod.Entry, mod.Files)); return session; }
                    catch { session.Dispose(); throw; }
                }
            });
            using var image = packs.Bind<BinaryResource>(new("island", "Crystal"));
            int Score() => ModDispatch.TryInvoke(gameplay.GetName().Name + ":score.award.v1", null, [10],
                (_, args) => args[0], out var score) ? (int)score : 10;
            if (Score() != 10 || image.Value.Bytes.Length != 1)
            {
                throw new Exception("Unexpected installed resources.");
            }

            using (var watcher = new PackWatcher(packs, glow, crystal))
            {
                if (!SpinWait.SpinUntil(watcher.Pump, TimeSpan.FromSeconds(10)))
                {
                    throw new TimeoutException();
                }

                if (Score() != 13 || image.Value.Bytes.Length != 256 * 256 * 4)
                {
                    throw new Exception("Mod and image did not activate.");
                }

                Build("Crystal");
                if (!SpinWait.SpinUntil(watcher.Pump, TimeSpan.FromSeconds(10)) || Score() != 13)
                {
                    throw new Exception("Failed hot reload or duplicate mod hook.");
                }
            }
            using var empty = packs.Prepare([]);
            packs.Apply(empty);
            if (Score() != 10 || image.Value.Bytes.Length != 1)
            {
                throw new Exception("Mod or image still active.");
            }

            Console.WriteLine("PASS bundled examples, watch, Lua hook and image swap: 10 -> 13 -> 13 -> 10");
        }
        finally { temp.Delete(true); }
    }
}
