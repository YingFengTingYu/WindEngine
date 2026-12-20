using WindEngine.Resources.Loading;

namespace WindEngine.Resources;

internal sealed class ResourceEntry(ResourceDescriptor descriptor, IResourcePackage package)
{
    internal ResourceDescriptor Descriptor { get; } = descriptor;
    internal IResourcePackage Package { get; } = package;

    internal object Asset;
    internal ResourcePayload Payload;
    internal ResourcePreparation Preparation;
    internal List<IDisposable> Dependencies;
    internal ResourceLoader Loader;
    internal ResourceEntry SharedSource;
    internal ResourceLoadStatistics Statistics;
    internal int PreloadLeases;
    internal int Leases;
    internal long LoadOrder;
    internal bool Loading;
    internal bool Mounted = true;
}
