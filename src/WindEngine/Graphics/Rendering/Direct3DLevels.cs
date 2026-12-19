using System;
using System.Linq;

namespace WindEngine.Graphics.Rendering;

// Native D3D_FEATURE_LEVEL values, shared by the desktop drivers. These are deliberately
// internal: the public API reports features rather than vendor-specific version numbers.
internal enum D3DFeatureLevel
{
    Level91 = 0x9100,
    Level92 = 0x9200,
    Level93 = 0x9300,
    Level100 = 0xA000,
    Level101 = 0xA100,
    Level110 = 0xB000,
    Level111 = 0xB100,
    Level120 = 0xC000,
    Level121 = 0xC100,
    Level122 = 0xC200
}

internal static class Direct3DLevels
{
    internal static uint Version(this D3DFeatureLevel level)
        => (uint)(((int)level >> 12) * 100 + (((int)level >> 8) & 15) * 10);

    internal static string Display(this D3DFeatureLevel level)
        => $"{(int)level >> 12}.{((int)level >> 8) & 15}";

    // Normally prefer the highest supported level. Tests can request one level per device.
    internal static D3DFeatureLevel[] Requested(D3DFeatureLevel floor, D3DFeatureLevel ceiling, string requestedLevel)
    {
        D3DFeatureLevel[] levels =
        [
            D3DFeatureLevel.Level122, D3DFeatureLevel.Level121, D3DFeatureLevel.Level120,
            D3DFeatureLevel.Level111, D3DFeatureLevel.Level110, D3DFeatureLevel.Level101,
            D3DFeatureLevel.Level100, D3DFeatureLevel.Level93, D3DFeatureLevel.Level92, D3DFeatureLevel.Level91
        ];

        var requested = levels.Where(level => level >= floor && level <= ceiling &&
            (requestedLevel == null || level.Display() == requestedLevel)).ToArray();
        if (requested.Length == 0) throw new ArgumentOutOfRangeException(nameof(requestedLevel));
        return requested;
    }
}
