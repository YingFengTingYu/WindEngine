using System;
using System.IO;
using System.Threading.Tasks;
using WindEngine.App.Storage;
using WindEngine.Assets.Delivery;
using WindEngine.Assets.Storage;
using WindEngine.Resources;
using WindEngine.Resources.Loaders;

internal static class Archive
{
    // The fixture is immutable. Never regenerate it with the version under test.
    public static async Task Check(string root)
    {
        var settings = new UserDataRegistry(new DirectoryUserData(root));
        var saves = new KeyValueUserData(settings);
        if (settings.GetString("name") != "风车🌱" || settings.GetInt("stage") != 17 ||
            settings.GetBool("music") != false || settings.GetDouble("gain") != 0.625 ||
            saves.Read("slots/one") is not [0, 1, 127, 128, 255] ||
            saves.Read("slots/empty") is not [] || saves.Read("slots/missing") != null)
            throw new InvalidDataException("dev.101 settings or key/value saves were not preserved.");

        using var snapshot = await AssetDelivery.OpenAsync("archive", "archive.catalog",
            new LooseAssetStorage(root), null, AssetNetworkPolicy.Offline);
        await snapshot.PrepareAsync(["main"]);
        using var manager = new ResourceManager();
        manager.Register(new BinaryResourceLoader());
        manager.MountAssetCatalog("archive", "archive.catalog", snapshot);
        using var badge = manager.Get<BinaryResource>(new ResourceId("archive", "Badge")).Load();
        if (badge.Value.Bytes.Span is not [0, 1, 127, 128, 255])
            throw new InvalidDataException("dev.101 catalog or bundle no longer loads.");
        Console.WriteLine("PASS dev.101 catalog, bundle, settings and saves on " + Environment.Version);
    }
}
