using WindEngine.Graphics.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Rendering;

/// <summary>Palette indices (four unsigned 16-bit integers), followed by four normalized float weights.
/// All four indices must be valid, including slots with zero weight.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct MeshSkinWeights(ushort a, ushort b, ushort c, ushort d, Vector4 weights)
{
    public readonly ushort A = a, B = b, C = c, D = d;
    public readonly Vector4 Weights = weights;

    public static void Validate(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount, int maxSkinJoints)
    {
        MeshVertex3D.Validate(vertices, indices);
        if (jointCount <= 0 || jointCount > maxSkinJoints || jointCount > ushort.MaxValue + 1)
            throw new ArgumentOutOfRangeException(nameof(jointCount));
        if (weights.Length != vertices.Length) throw new ArgumentException("Each vertex requires one set of skin weights.", nameof(weights));
        foreach (ref readonly var skin in BclCompat.ReadOnlyItems(weights))
        {
            Vector4 w = skin.Weights;
            if (skin.A >= jointCount || skin.B >= jointCount || skin.C >= jointCount || skin.D >= jointCount ||
                w.X < 0 || w.Y < 0 || w.Z < 0 || w.W < 0 || !(MathF.Abs(w.X + w.Y + w.Z + w.W - 1f) <= .0001f))
                throw new ArgumentException("Expected valid palette indices and finite nonnegative weights summing to one.", nameof(weights));
        }
    }

    /// <summary>Checks the palette length. Shared static/skinned draw paths use zero joints and an empty span for static geometry.</summary>
    public static void ValidatePalette(ReadOnlySpan<Matrix4x4> palette, int jointCount)
    {
        if (palette.Length != jointCount)
            throw new ArgumentException("Palette must match the mesh's joint count.", nameof(palette));
    }
}

/// <summary>Unlit linear-blend skinning on shared immutable bind geometry. Palette entries transform bind-space
/// vertices into model space, followed by the row-vector world-view-projection matrix. All spans are borrowed only
/// during the call. Later draws with another palette must preserve earlier recorded draws.</summary>
public interface ISkinnedMeshDevice : IStaticMeshDevice
{
    int MaxSkinJoints { get; }
    IStaticMesh CreateSkinnedMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount);
    void DrawSkinnedMesh(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette, in Matrix4x4 worldViewProjection,
        Image? texture, Vector4 tint, float alphaCutoff = 0f);
}
