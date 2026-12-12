using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using System.Numerics;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Graphics.Rendering;

/// <summary>Direction points from the surface towards the light. Fog distances are measured in world units.</summary>
public readonly record struct MeshLighting3D(Vec3 Ambient, Vec3 LightColor, Vec3 DirectionToLight, LinearFog3D? Fog = null)
{
    public static MeshLighting3D Unlit => new(Vec3.One, Vec3.Zero, Vec3.UnitY);
}
public readonly record struct LinearFog3D(Vec3 Color, Vec3 CameraPosition, float Start, float End);

/// <summary>Indexed mesh with Gouraud diffuse lighting and linear distance fog.
/// Vertex lighting is prepared on the CPU when the lighting or world transform changes.
/// The graphics device interpolates diffuse and fog colors and applies fog after texture sampling.</summary>
public sealed class LitMesh3D : IStaticMesh
{
    private readonly IDynamicMeshDevice device;
    private readonly IStaticMesh mesh;
    private readonly MeshVertex3D[] source, shaded;
    private Matrix4x4 lastWorld;
    private MeshLighting3D lastLighting;
    private bool prepared, disposed;

    public LitMesh3D(IDynamicMeshDevice device, ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
    {
        this.device = device ?? throw new ArgumentNullException(nameof(device));
        MeshVertex3D.Validate(vertices, indices);
        source = vertices.ToArray();
        shaded = new MeshVertex3D[source.Length];
        mesh = device.CreateDynamicMesh(vertices, indices);
    }

    /// <summary>Replaces positions, normals, UVs and colors while keeping the indices and vertex count.</summary>
    public void UpdateVertices(ReadOnlySpan<MeshVertex3D> vertices)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (vertices.Length != source.Length) throw new ArgumentException("Dynamic mesh vertex count changed.", nameof(vertices));
        vertices.CopyTo(source);
        prepared = false;
    }

    public void Draw(in Matrix4x4 world, in Matrix4x4 viewProjection, in MeshMaterial3D material, in MeshLighting3D lighting)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        float threshold = material.DrawThreshold;
        if (!(material.Tint.W is >= 0 and <= 1)) throw new ArgumentOutOfRangeException(nameof(material));
        if (!prepared || world != lastWorld || lighting != lastLighting)
        {
            Prepare(world, lighting);
            device.UpdateMeshVertices(mesh, shaded);
            lastWorld = world;
            lastLighting = lighting;
            prepared = true;
        }
        // For prepared vertices the normal slot carries additive RGB. The negative tint
        // alpha selects this vertex layout while retaining the ordinary draw's blend mode.
        var tint = material.Tint;
        tint.W = -1f - tint.W;
        device.DrawMesh(mesh, world * viewProjection, material.Texture, tint, threshold);
    }

    private void Prepare(in Matrix4x4 world, in MeshLighting3D light)
    {
        if (!SpatialBounds.IsFinite(light.Ambient) || !SpatialBounds.IsFinite(light.LightColor) || !SpatialBounds.IsFinite(light.DirectionToLight))
            throw new ArgumentException("Lighting vectors must be finite.", nameof(light));
        bool directional = light.LightColor != Vec3.Zero;
        Vec3 direction = directional ? Vec3.Normalize(light.DirectionToLight) : Vec3.Zero;
        Matrix4x4 normalMatrix = default;
        if (directional && (!SpatialBounds.IsFinite(direction) || !Matrix4x4.Invert(world, out normalMatrix)))
            throw new ArgumentException("Directional lighting requires a valid light direction and invertible world transform.");
        normalMatrix = Matrix4x4.Transpose(normalMatrix);
        if (light.Fog is { } fog && (!SpatialBounds.IsFinite(fog.Color) || !SpatialBounds.IsFinite(fog.CameraPosition)
            || !float.IsFinite(fog.Start) || !float.IsFinite(fog.End) || fog.Start < 0 || fog.End <= fog.Start))
            throw new ArgumentException("Fog requires a finite color and camera position, and increasing nonnegative distances.");
        for (int i = 0; i < source.Length; i++)
        {
            ref readonly var vertex = ref source[i];
            Vec3 intensity = light.Ambient;
            if (directional)
            {
                Vec3 normal = Vec3.TransformNormal(vertex.Normal, normalMatrix);
                float length = normal.Length();
                if (length > 0) intensity += light.LightColor * MathF.Max(0, Vec3.Dot(normal / length, direction));
            }
            Vec3 emission = Vec3.Zero;
            if (light.Fog is { } f)
            {
                float distance = Vec3.Distance(Vec3.Transform(vertex.Position, world), f.CameraPosition);
                float amount = Math.Clamp((distance - f.Start) / (f.End - f.Start), 0, 1);
                intensity *= 1 - amount;
                emission = f.Color * amount;
            }
            shaded[i] = new(vertex.Position, emission, vertex.TexCoord, vertex.Color * new Vector4(intensity, 1));
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        mesh.Dispose();
    }
}
