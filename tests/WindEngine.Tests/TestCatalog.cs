using WindEngine.Assets.Storage;
using WindEngine.Graphics.Imaging;
using System.Text.Json;
using WindEngine;
using WindEngine.Assets;
using WindEngine.Build;

internal sealed class TestCatalog : IAssetStorage
{
    private readonly Dictionary<string, byte[]> files;
    private readonly string package;
    internal long StoredBytes => files.Values.Sum(file => (long)file.Length);

    internal TestCatalog(string package, IEnumerable<CompiledResource> resources, bool compress = true)
    {
        this.package = package;
        using var manifest = JsonDocument.Parse(JsonSerializer.Serialize(new { package, compress }));
        using var builder = new AssetBundleBuilder(manifest.RootElement);
        foreach (var asset in resources) builder.Add(asset);
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            builder.Write(Path.Combine(directory.FullName, package + ".catalog"));
            files = Directory.GetFiles(directory.FullName).ToDictionary(Path.GetFileName, File.ReadAllBytes, StringComparer.Ordinal);
        }
        finally { directory.Delete(true); }
    }

    public Stream OpenRead(string name) => new MemoryStream(files[name], writable: false);
    internal AssetPackage Open() => new(package, package + ".catalog", this);
    internal static CompiledResource Image(string id, string group, int width, int height, byte[] rgba) =>
        BundleImageCompiler.Encode(id, group, width, height, rgba, "rgba8888", null);
}
