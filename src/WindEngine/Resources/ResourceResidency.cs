#nullable enable annotations
using WindEngine.Graphics.Imaging;

namespace WindEngine.Resources;

/// <summary>Load order is zero before the first successful load and survives unloading.
/// Dimensions refer to the physical backing texture of a loaded image, or zero otherwise.</summary>
public readonly record struct ResourceResidency(ResourceId Id, string Type, int LeaseCount,
    long LastLoadOrder, bool IsLoaded, int TextureWidth, int TextureHeight)
{
    internal static ResourceResidency Capture(ResourceEntry entry)
    {
        var image = entry.Asset as Image;
        return new(entry.Descriptor.Id, entry.Descriptor.Type, entry.Leases, entry.LoadOrder, entry.Asset != null,
            image?.TextureWidth ?? 0, image?.TextureHeight ?? 0);
    }
}
