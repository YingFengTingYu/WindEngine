using WindEngine.Assets.Storage;
using System.Security.Cryptography;
using System.Text.Json;
using WindEngine.Assets.Catalog;
using WindEngine.Build;

internal static class AssetStorageTests
{
    internal static void OfflineArchive()
    {
        var root = Directory.CreateTempSubdirectory();
        string directory = root.FullName;
        string output = Path.Combine(directory, "Game.content");
        string clean = Path.Combine(directory, "Clean.content");
        try
        {
            var original = BuildCatalog(directory, "game", 1, 2);
            // Reproduce an existing archive with a previous commit, even when its latest inventory is current.
            PortableContent.Build(directory, output);
            using var reader = new ContentArchive(output);
            var current = BuildCatalog(directory, "game", 3, 2);
            var hashes = current.Bundles.ToDictionary(b => b.Hash + ".bundle", b => b.Hash);
            hashes.Add("game.catalog", Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(directory, "game.catalog")))));
            ContentArchive.Publish(output, hashes, new LooseAssetStorage(directory));
            PortableContent.Build(directory, clean);
            if (new FileInfo(output).Length <= new FileInfo(clean).Length) throw new Exception("Missing archive history in fixture.");

            for (byte version = 3; version <= 5; version++)
            {
                if (version > 3) BuildCatalog(directory, "game", version, 2);
                if (WindEngine.Build.Program.Main(["content", directory, output]) != 0) throw new Exception("Content build failed.");
                File.Delete(clean);
                PortableContent.Build(directory, clean);
                if (!File.ReadAllBytes(output).AsSpan().SequenceEqual(File.ReadAllBytes(clean)))
                    throw new Exception("Offline build retained bytes from an earlier snapshot.");
            }
            using var old = reader.OpenRead(original.Bundles.Single(b => b.Name == "home").Hash + ".bundle");
            old.Seek(-1, SeekOrigin.End);
            if (old.ReadByte() != 1) throw new Exception("Previous archive reader lost its snapshot.");

            byte[] saved = File.ReadAllBytes(output);
            var broken = BuildCatalog(directory, "game", 6, 2);
            string bad = broken.Bundles.Single(b => b.Name == "home").Hash + ".bundle";
            File.WriteAllBytes(Path.Combine(directory, bad), [0]);
            var before = Directory.GetFiles(directory).Order().ToArray();
            try { PortableContent.Build(directory, output); throw new Exception("Accepted damaged input."); }
            catch (InvalidDataException) { }
            if (!saved.AsSpan().SequenceEqual(File.ReadAllBytes(output)) || !before.SequenceEqual(Directory.GetFiles(directory).Order()))
                throw new Exception("Failed build changed the archive, removed loose files or left a temporary file.");
        }
        finally { root.Delete(true); }
    }

    internal static void OfflineBundles()
    {
        var root = Directory.CreateTempSubdirectory();
        string directory = root.FullName;
        string output = Path.Combine(directory, "Game.content");
        try
        {
            var game = BuildCatalog(directory, "game", 1, 2);
            var shared = game.Bundles.Single(b => b.Name == "skin").Hash + ".bundle";
            var obsolete = game.Bundles.Single(b => b.Name == "home").Hash + ".bundle";
            BuildCatalog(directory, "extra", 3, 2);
            File.Delete(Path.Combine(directory, "extra.catalog.files"));
            PortableContent.Build(directory, output);
            BuildCatalog(directory, "game", 4, 5);
            string unrelated = Path.Combine(directory, "artist.bundle");
            File.WriteAllText(unrelated, "unrelated");
            string renamed = Path.Combine(directory, new string('0', 64) + ".bundle");
            File.Copy(Path.Combine(directory, shared), renamed);
            string invalid = Path.Combine(directory, "broken.catalog");
            File.WriteAllBytes(invalid, [0]);
            try { PortableContent.Build(directory, output); throw new Exception("Accepted an unreadable catalog."); }
            catch (InvalidDataException) { }
            if (!File.Exists(Path.Combine(directory, obsolete))) throw new Exception("Pruned without a complete catalog inventory.");
            File.Delete(invalid);

            PortableContent.Build(directory, output, startupOnly: true);
            using (var startup = new ContentArchive(output))
                if (startup.Names.Contains(shared) || startup.Names.Count() != 4) throw new Exception("Unexpected startup content.");
            if (File.Exists(Path.Combine(directory, obsolete)) || !File.Exists(Path.Combine(directory, shared)))
                throw new Exception("Cleanup must use all catalogs, including optional bundles.");
            PortableContent.Build(directory, output);
            using (var full = new ContentArchive(output))
                if (!full.Names.Contains(shared)) throw new Exception("Lost an optional bundle after a startup build.");
            BuildCatalog(directory, "extra", 3, 6);
            PortableContent.Build(directory, output);
            if (File.Exists(Path.Combine(directory, shared)) || !File.Exists(unrelated) || !File.Exists(renamed))
                throw new Exception("Cleanup did not respect the last catalog reference or unrelated files.");
        }
        finally { root.Delete(true); }
    }

    private static AssetCatalog BuildCatalog(string directory, string package, byte home, byte skin)
    {
        using var manifest = JsonDocument.Parse($$"""
            {"package":"{{package}}","compress":false,
             "bundles":{"startup":["home"],"rules":[{"match":".+","name":"$0"}]}
            }
            """);
        using var builder = new AssetBundleBuilder(manifest.RootElement);
        byte[] bytes = new byte[1024 * 1024];
        bytes[^1] = home;
        builder.Add(new("Home", "home", "wind.binary", 1, bytes));
        builder.Add(new("Skin", "skin", "wind.binary", 1, new byte[] { skin }));
        string path = Path.Combine(directory, package + ".catalog");
        builder.Write(path);
        using var input = File.OpenRead(path);
        return AssetMetadata.ReadCatalog(input);
    }

    internal static void Portable()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        string path = Path.Combine(directory, "Game.content");
        try
        {
            var files = new Dictionary<string, byte[]> { ["map"] = "abc"u8.ToArray(), ["catalog"] = "old"u8.ToArray() };
            var sources = new LooseAssetStorage(name => new MemoryStream(files[name], writable: true));
            Dictionary<string, string> Hashes() => files.ToDictionary(p => p.Key, p => Convert.ToHexStringLower(SHA256.HashData(p.Value)));
            ContentArchive.Publish(path, Hashes(), sources);
            using var old = new ContentArchive(path);
            string mapHash = Hashes()["map"];
            int attempts = 0;
            bool Verify() => ++attempts > 1;
            if (old.VerifyEntry("map", mapHash, 3, Verify) ||
                !old.VerifyEntry("map", mapHash, 3, Verify) ||
                !old.VerifyEntry("map", mapHash, 3, Verify) ||
                old.VerifyEntry("map", mapHash, 4, Verify) ||
                old.VerifyEntry("map", Hashes()["catalog"], 3, Verify) || attempts != 2)
                throw new Exception("Only successful checks for the exact archive entry should be reused.");
            using (var reopened = new ContentArchive(path))
                if (reopened.VerifyEntry("map", mapHash, 3, () => false))
                    throw new Exception("A different archive inherited a verification result.");
            using var first = old.OpenRead("map");
            using var second = old.OpenRead("map");
            using var version = old.OpenRead("catalog");
            old.Dispose();
            if (first.CanWrite || first.ReadByte() != 'a' || first.ReadByte() != 'b' || second.ReadByte() != 'a') throw new Exception();
            try { first.WriteByte(0); throw new Exception(); } catch (NotSupportedException) { }
            try { first.Seek(1, SeekOrigin.End); throw new Exception(); } catch (IOException) { }
            files["catalog"] = "new"u8.ToArray();
            var wrong = Hashes();
            files["art"] = new byte[145000];
            wrong["art"] = new string('0', 64);
            try { ContentArchive.Publish(path, wrong, sources); throw new Exception(); } catch (InvalidDataException) { }
            using (var afterFailure = new ContentArchive(path))
            using (var live = afterFailure.OpenRead("catalog"))
                if (live.ReadByte() != 'o') throw new Exception("Incomplete content commit became visible.");
            ContentArchive.Publish(path, Hashes(), sources);
            long size = new FileInfo(path).Length;
            ContentArchive.Publish(path, Hashes(), sources);
            if (new FileInfo(path).Length != size || version.ReadByte() != 'o') throw new Exception("Changed snapshot or repeated commit.");
            using var current = new ContentArchive(path);
            using var updated = current.OpenRead("catalog");
            if (updated.ReadByte() != 'n' || !current.Names.Contains("art")) throw new Exception();
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
