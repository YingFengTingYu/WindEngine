#nullable enable annotations
using WindEngine.Graphics.Imaging;

namespace WindEngine.Resources;

/// <summary>Load order is zero before the first successful load and survives unloading.
/// Dimensions refer to the physical backing texture of a loaded image, or zero otherwise.</summary>
public readonly record struct ResourceResidency(ResourceId Id, string Type, int LeaseCount,
    long LastLoadOrder, bool IsLoaded, int TextureWidth, int TextureHeight)
{
    public ResourceVariant? Variant { get; internal init; }
    public string Group { get; internal init; } = "";
    public string Bundle { get; internal init; } = "";
    /// <summary>Subset of LeaseCount held by active preloads, including entries awaiting a slower subscriber.</summary>
    public int PreloadLeaseCount { get; internal init; }
    /// <summary>True when this view borrows an instance from its owner. Bytes are charged to the owner.</summary>
    public bool IsShared { get; internal init; }
    /// <summary>Length of the retained input slice. Shared buffers can back multiple slices.</summary>
    public long RetainedPayloadBytes { get; internal init; }
    public bool IsTextureResident { get; internal init; }
    /// <summary>Device allocation estimate for this physical page. Borrowed images and atlas regions contribute zero.</summary>
    public long ResidentTextureBytes { get; internal init; }
    public ResourceLoadStatistics Statistics { get; internal init; } = ResourceLoadStatistics.Empty;

    internal static ResourceResidency Capture(ResourceEntry entry)
    {
        var image = entry.Asset as Image;
        bool resident = image?.IsResident == true;
        // GetRenderSource would upload deferred pages and change LRU order.
        var device = image is Textures.AssetImage ? image.ParentImage as DeviceImage : image as DeviceImage;
        bool shared = entry.SharedSource != null;
        return new(entry.Descriptor.Id, entry.Descriptor.Type, entry.Leases, entry.LoadOrder, entry.Asset != null,
            image?.TextureWidth ?? 0, image?.TextureHeight ?? 0)
        {
            Group = entry.Descriptor.Group,
            Variant = entry.Descriptor.Selected?.Variant,
            Bundle = entry.Descriptor.Selected?.Bundle ?? "",
            PreloadLeaseCount = entry.PreloadLeases,
            IsShared = shared,
            RetainedPayloadBytes = entry.Payload?.Bytes.Length ?? 0,
            IsTextureResident = resident,
            ResidentTextureBytes = resident && !shared ? device?.StorageBytes ?? 0 : 0,
            Statistics = entry.Statistics is { } statistics ? statistics with { } : ResourceLoadStatistics.Empty
        };
    }
}
