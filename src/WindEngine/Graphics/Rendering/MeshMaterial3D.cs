using WindEngine.Graphics.Imaging;
using System.Numerics;

namespace WindEngine.Graphics.Rendering;

/// <summary>Controls depth writes and how the base texture, vertex color and tint are composited.</summary>
public enum MeshAlphaMode { Opaque, Mask, Blend }

public readonly record struct MeshMaterial3D(Image? Texture, Vector4 Tint, MeshAlphaMode AlphaMode = MeshAlphaMode.Opaque, float AlphaCutoff = .5f)
{
    public static MeshMaterial3D Default => new(null, Vector4.One);
    // Negative one is outside the original serialized [0,1] alpha-test range.
    public const float Blended = -1f;
    public static bool IsValidThreshold(float value) => value == Blended || value is >= 0f and <= 1f;
    public float DrawThreshold => AlphaMode switch
    {
        MeshAlphaMode.Opaque => 0,
        MeshAlphaMode.Mask when AlphaCutoff is >= 0f and <= 1f => AlphaCutoff,
        MeshAlphaMode.Blend => Blended,
        _ => throw new ArgumentOutOfRangeException(nameof(AlphaMode), "Invalid material mode or alpha cutoff.")
    };
}

public static class MeshMaterialDrawing
{
    public static void DrawMesh(this IStaticMeshDevice device, IStaticMesh mesh, in Matrix4x4 worldViewProjection, in MeshMaterial3D material)
        => device.DrawMesh(mesh, worldViewProjection, material.Texture, material.Tint, material.DrawThreshold);
}
