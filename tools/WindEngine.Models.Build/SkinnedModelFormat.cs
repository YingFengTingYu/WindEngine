namespace WindEngine;

/// <summary>Versioned bundle representation of a skeleton, weighted primitives and local TRS animation clips.</summary>
internal static class SkinnedModelFormat
{
    internal const string Type = "wind.skinnedModel";
    internal const int Version = 1;
    internal const uint Magic = 0x314b5357; // WSK1, little endian
    internal const int VertexBytes = 60; // XYZ, normal, UV, RGBA8, 4 x uint16 joints, 4 x float weights
}
