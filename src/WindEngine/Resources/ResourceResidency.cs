namespace WindEngine.Resources;

/// <summary>Load order is zero before the first successful load and survives unloading.
/// Dimensions refer to the physical backing texture of a loaded image, or zero otherwise.</summary>
public readonly record struct ResourceResidency(ResourceId Id, string Type, int LeaseCount,
    long LastLoadOrder, bool IsLoaded, int TextureWidth, int TextureHeight);
