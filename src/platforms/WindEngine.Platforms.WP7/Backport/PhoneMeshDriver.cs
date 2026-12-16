using System;
using System.Numerics;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using Matrix = System.Numerics.Matrix4x4;
using Tint4 = System.Numerics.Vector4;

namespace WindEngine.Platforms.WP7;

// Compile only into the phone conversion input. ILBackport strips the readonly attribute
// from 'in' parameters but keeps modreq(InAttribute). Implement those slots before lowering
// so the SDK compiler sees ordinary value parameters when overriding the mesh draw call.
public abstract class PhoneMeshDriver : GraphicsImageAccess, IStaticMeshDevice
{
    public abstract IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices);
    public abstract void ClearDepth(float depth = 1);
    public abstract void DrawMesh(IStaticMesh mesh, Matrix matrix, Image texture, Tint4 tint, float alphaCutoff = 0);

    public int MaxInstancesPerDraw => 1;

    void IStaticMeshDevice.DrawMesh(IStaticMesh mesh, in Matrix matrix, Image texture, Tint4 tint, float alphaCutoff)
        => DrawMesh(mesh, matrix, texture, tint, alphaCutoff);

    void IStaticMeshDevice.DrawInstances(IStaticMesh mesh, ReadOnlySpan<Matrix> worlds, in Matrix viewProjection,
        Image texture, Tint4 tint, float alphaCutoff)
    {
        foreach (ref readonly var world in BclCompat.ReadOnlyItems(worlds))
            DrawMesh(mesh, world * viewProjection, texture, tint, alphaCutoff);
    }
}
