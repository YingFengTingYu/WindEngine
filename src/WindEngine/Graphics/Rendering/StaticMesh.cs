using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Graphics.Rendering;

[StructLayout(LayoutKind.Sequential)]
public readonly struct MeshVertex3D(Vec3 position, Vec3 normal, Vec2 texCoord, Vector4 color)
{
    public readonly Vec3 Position = position;
    public readonly Vec3 Normal = normal;
    public readonly Vec2 TexCoord = texCoord;
    public readonly Vector4 Color = color;

    public static void Validate(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
    {
        if (vertices.IsEmpty || indices.IsEmpty || indices.Length % 3 != 0)
            throw new ArgumentException("A static mesh requires vertices and an indexed triangle list.");
        foreach (uint index in BclCompat.ReadOnlyItems(indices))
            if (index >= (uint)vertices.Length)
                throw new ArgumentOutOfRangeException(nameof(indices), "Triangle index exceeds vertex count.");
    }
}

/// <summary>Indexed geometry owned by the graphics device that uploaded it.</summary>
public interface IStaticMesh : IDisposable { }

/// <summary>Unlit, two-sided triangle meshes on the current render target.
/// Opaque and alpha-tested fragments write color and depth. Blended fragments test depth without writing it.
/// Matrices use System.Numerics row vectors and a clip depth range of zero to one.</summary>
public interface IStaticMeshDevice
{
    IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices);
    /// <summary>Number of transforms that share a hardware draw. A value of one uses individual indexed draws.</summary>
    int MaxInstancesPerDraw => 1;
    void DrawInstances(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> worlds, in Matrix4x4 viewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0f)
    {
        foreach (ref readonly var world in BclCompat.ReadOnlyItems(worlds)) DrawMesh(mesh, world * viewProjection, texture, tint, alphaCutoff);
    }
    void ClearDepth(float depth = 1f);
    void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0f);
}

/// <summary>Fixed-topology meshes whose vertices can be replaced without invalidating previous draws.
/// Vertex and index spans are borrowed for the duration of each call. All operations run on the render thread.</summary>
public interface IDynamicMeshDevice : IStaticMeshDevice
{
    IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices);

    /// <summary>Replaces all vertices of a live dynamic mesh owned by this device. The count must match creation.</summary>
    void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices);
}

public static class StaticMeshDevices
{
    public static IStaticMeshDevice Get(IGraphicsDriver driver)
    {
        BclCompat.ThrowIfNull(driver);
        if (driver is IStaticMeshDevice mesh && driver is not IGraphicsProfileSource { Profile.NoMeshes: true })
            return mesh;
        throw new NotSupportedException($"{driver.GetType().Name} does not support static meshes.");
    }
}
