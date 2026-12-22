using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using WindEngine.App.Storage;
using WindEngine.Assets.Delivery;
using WindEngine.Assets.Storage;
using WindEngine.Resources;
using WindEngine.Resources.Loaders;

internal static class Archive
{
    // The fixture is immutable. Never regenerate it with the version under test.
    public static async Task Check(string fixtures)
    {
        await CheckVersion(fixtures, "dev.100", 16);
        await CheckVersion(fixtures, "dev.101", 17);
        await CheckVersion(fixtures, "preview.3", 18);
        await CheckRepair(Path.Combine(fixtures, "dev.101"));
        await CheckRepair(Path.Combine(fixtures, "preview.3"));
    }

    private static async Task CheckRepair(string root)
    {
        var hashes = Directory.GetFiles(root).Where(f => Path.GetExtension(f) is ".catalog" or ".bundle")
            .ToDictionary(f => Path.GetFileName(f), f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))).ToLowerInvariant());
        string file = hashes.Keys.Single(f => f.EndsWith(".bundle", StringComparison.Ordinal));
        byte[] bundle = File.ReadAllBytes(Path.Combine(root, file));
        var source = new LooseAssetStorage(root);
        string path = Path.GetTempFileName();
        try
        {
            ContentArchive.Publish(path, hashes, source);
            using var archive = new ContentArchive(path);
            using var delivery = await AssetDelivery.OpenAsync("archive", "archive.catalog", archive, null, AssetNetworkPolicy.Offline);
            await delivery.PrepareAsync(["main"]);
            int offset = File.ReadAllBytes(path).AsSpan().IndexOf(bundle);
            if (offset < 0) throw new InvalidDataException("Fixture bundle missing in archive.");
            using (var writer = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
            {
                writer.Position = offset + bundle.Length - 1;
                writer.WriteByte((byte)(bundle[^1] ^ 1));
            }
            try { await delivery.PrepareAsync(["main"]); throw new Exception("Previously verified bundle was accepted after corruption."); }
            catch (InvalidDataException) { }

            ContentArchive.Publish(path, hashes, source);
            using var repaired = new ContentArchive(path);
            using var reopened = await AssetDelivery.OpenAsync("archive", "archive.catalog", repaired, null, AssetNetworkPolicy.Offline);
            await reopened.PrepareAsync(["main"]);
            using var input = reopened.OpenRead(file);
            if (Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant() != hashes[file])
                throw new InvalidDataException("Incorrect bundle after archive repair.");
            Console.WriteLine("PASS in-place corruption and archive repair on " + Environment.Version);
        }
        finally { File.Delete(path); }
    }

    private static async Task CheckVersion(string fixtures, string version, int stage)
    {
        var root = Path.Combine(fixtures, version);
        var settings = new UserDataRegistry(new DirectoryUserData(root));
        var saves = new KeyValueUserData(settings);
        if (settings.GetString("name") != "风车🌱" || settings.GetInt("stage") != stage ||
            settings.GetBool("music") != false || settings.GetDouble("gain") != 0.625 ||
            saves.Read("slots/one") is not [0, 1, 127, 128, 255] ||
            saves.Read("slots/empty") is not [] || saves.Read("slots/missing") != null)
            throw new InvalidDataException($"{version} settings or key/value saves were not preserved.");

        using var snapshot = await AssetDelivery.OpenAsync("archive", "archive.catalog",
            new LooseAssetStorage(root), null, AssetNetworkPolicy.Offline);
        await snapshot.PrepareAsync(["main"]);
        using var manager = new ResourceManager();
        manager.Register(new BinaryResourceLoader());
        manager.MountAssetCatalog("archive", "archive.catalog", snapshot);
        using var badge = manager.Get<BinaryResource>(new ResourceId("archive", "Badge")).Load();
        if (badge.Value.Bytes.Span is not [0, 1, 127, 128, 255])
            throw new InvalidDataException($"{version} catalog or bundle no longer loads.");
        Console.WriteLine($"PASS {version} catalog, bundle, settings and saves on " + Environment.Version);
    }
}
