using WindEngine.Resources.Loaders;
using WindEngine.Resources;

namespace WindEngine.Text.Unicode;

internal static class EngineTextResources
{
    internal static T Read<T>(ResourceRef<BinaryResource> resource, Func<ReadOnlyMemory<byte>, T> parse)
    {
        using var lease = resource.Load();
        return parse(lease.Value.Bytes);
    }

    internal static T ReadStandalone<T>(string name, Func<ReadOnlyMemory<byte>, T> parse)
    {
        using var resources = new ResourceManager();
        resources.Register(new BinaryResourceLoader());
        resources.MountAssetCatalog("engine", "engine.catalog");
        return Read(resources.Get<BinaryResource>(new ResourceId("engine", name)), parse);
    }
}
