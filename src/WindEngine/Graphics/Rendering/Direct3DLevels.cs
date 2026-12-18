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

    // Descending, inclusive. Equal bounds request a single level for diagnostics.
    internal static D3DFeatureLevel[] Requested(string backend, D3DFeatureLevel floor, D3DFeatureLevel ceiling)
    {
        D3DFeatureLevel[] levels =
        [
            D3DFeatureLevel.Level122, D3DFeatureLevel.Level121, D3DFeatureLevel.Level120,
            D3DFeatureLevel.Level111, D3DFeatureLevel.Level110, D3DFeatureLevel.Level101,
            D3DFeatureLevel.Level100, D3DFeatureLevel.Level93, D3DFeatureLevel.Level92, D3DFeatureLevel.Level91
        ];

        D3DFeatureLevel Read(string bound, D3DFeatureLevel defaultLevel)
        {
            string name = $"WINDENGINE_{backend}_{bound}_FEATURE_LEVEL";
            string value = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(value) && backend == "D3D11" && bound == "MAX")
            {
                name = "PVZ_D3D11_MAX_FEATURE_LEVEL";
                value = Environment.GetEnvironmentVariable(name);
            }
            if (string.IsNullOrWhiteSpace(value)) return defaultLevel;
            string normalized = value.Trim().Replace('_', '.').ToLowerInvariant();
            if (normalized.StartsWith("fl", StringComparison.Ordinal)) normalized = normalized.Substring(2);
            if (normalized is "10" or "11" or "12") normalized += ".0";
            foreach (var level in levels)
                if (level >= floor && level <= ceiling && level.Display() == normalized) return level;
            throw new InvalidOperationException($"Unsupported {name} value '{value}'. Expected {floor.Display()} through {ceiling.Display()}.");
        }

        var min = Read("MIN", floor);
        var max = Read("MAX", ceiling);
        if (min > max) throw new InvalidOperationException($"{backend} minimum feature level exceeds the maximum.");
        return levels.Where(level => level >= min && level <= max).ToArray();
    }
}
