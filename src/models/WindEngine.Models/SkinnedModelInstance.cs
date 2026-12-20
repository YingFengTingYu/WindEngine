using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine;

/// <summary>A reusable pose, its GPU palettes and its CPU fallback vertex buffers. Sample and draw on the owning render thread.
/// Dispose the instance before releasing its model resource lease.</summary>
public sealed class SkinnedModelInstance : IDisposable
{
    private readonly record struct SampleTime(int Clip, float Seconds);
    private readonly record struct PoseKey(SampleTime First, SampleTime Second, float Blend, bool Layered = false);
    private readonly SkinnedModel model;
    private readonly SkinnedModel.Transform[] pose, blendPose;
    private readonly Matrix4x4[] world, gpuPalettes, skinMatrices, normalMatrices;
    private readonly bool[] rigid;
    private readonly IStaticMesh[] meshes;
    private readonly MeshVertex3D[] vertices;
    private readonly (float Depth, int Index)[] blended;
    private readonly Vector4[] centers;
    private PoseKey lastPose;
    private bool hasSample, dirty = true, transformsDirty = true, disposed;

    /// <summary>True when every primitive is skinned on the GPU. For mixed models see GpuPrimitiveCount.</summary>
    public bool UsesGpuSkinning => GpuPrimitiveCount == model.PrimitiveCount;
    public int GpuPrimitiveCount => model.GpuPrimitiveCount;

    internal SkinnedModelInstance(SkinnedModel model)
    {
        this.model = model;
        blended = model.BlendedCount == 0 ? [] : new (float, int)[model.BlendedCount];
        centers = model.BlendedCount == 0 ? [] : new Vector4[model.PrimitiveCount];
        pose = new SkinnedModel.Transform[model.NodeCount];
        blendPose = new SkinnedModel.Transform[model.NodeCount];
        world = new Matrix4x4[model.NodeCount];
        int maxVertices = 0, maxJoints = 0;
        foreach (var primitive in model.Primitives)
        {
            if (primitive.GpuMesh != null) continue;
            maxVertices = Math.Max(primitive.Vertices.Length, maxVertices);
            maxJoints = Math.Max(primitive.Joints.Length, maxJoints);
        }
        gpuPalettes = model.GpuPaletteLength == 0 ? [] : new Matrix4x4[model.GpuPaletteLength];
        vertices = maxVertices == 0 ? [] : new MeshVertex3D[maxVertices];
        skinMatrices = maxJoints == 0 ? [] : new Matrix4x4[maxJoints];
        normalMatrices = maxJoints == 0 ? [] : new Matrix4x4[maxJoints];
        rigid = maxJoints == 0 ? [] : new bool[maxJoints];
        meshes = UsesGpuSkinning ? [] : new IStaticMesh[model.PrimitiveCount];
        SetToRest(pose);
        if (UsesGpuSkinning) return;
        try
        {
            PreparePose(create: true);
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, Dispose);
        }
    }

    /// <summary>Samples local translation, rotation and scale in seconds. Negative loop times wrap;
    /// non-looping playback holds both endpoints. Unkeyed channels retain their rest values.</summary>
    public void Sample(int clip, float seconds, bool loop = true)
    {
        CheckLive();
        SampleTime time = ResolveTime(clip, seconds, loop);
        SetPose(new(time, default, 0));
    }

    /// <summary>Cross-fades two complete local poses. Rotations follow the shortest quaternion arc.
    /// Blend ranges from zero (first clip) through one (second clip).</summary>
    public void SampleBlended(int firstClip, float firstSeconds, int secondClip, float secondSeconds, float blend,
        bool loopFirst = true, bool loopSecond = true)
    {
        CheckLive();
        if (!(blend >= 0 && blend <= 1)) throw new ArgumentOutOfRangeException(nameof(blend));
        SampleTime first = ResolveTime(firstClip, firstSeconds, loopFirst);
        SampleTime second = ResolveTime(secondClip, secondSeconds, loopSecond);
        SetPose(blend == 1 ? new(second, default, 0) : new(first, blend == 0 ? default : second, blend));
    }

    /// <summary>Samples a base pose, then replaces only channels keyed by the override clip.
    /// Unkeyed joints and individual unkeyed TRS components continue to follow the base clip.</summary>
    public void SampleLayered(int baseClip, float baseSeconds, int overrideClip, float overrideSeconds,
        bool loopBase = true, bool loopOverride = false)
    {
        CheckLive();
        SetPose(new(ResolveTime(baseClip, baseSeconds, loopBase), ResolveTime(overrideClip, overrideSeconds, loopOverride), 0, true));
    }

    private SampleTime ResolveTime(int clip, float seconds, bool loop)
    {
        if ((uint)clip >= (uint)model.Clips.Length) throw new ArgumentOutOfRangeException(nameof(clip));
        if (!float.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        float duration = model.Clips[clip].Duration;
        if (loop)
        {
            seconds %= duration;
            if (seconds < 0) seconds += duration;
        }
        else seconds = Math.Clamp(seconds, 0, duration);
        return new(clip, seconds);
    }

    private void SetPose(PoseKey key)
    {
        if (hasSample && lastPose == key) return;
        SetToRest(pose);
        Apply(key.First, pose);
        if (key.Layered) Apply(key.Second, pose);
        else if (key.Blend > 0)
        {
            SetToRest(blendPose);
            Apply(key.Second, blendPose);
            for (int i = 0; i < pose.Length; i++) pose[i] = pose[i].Blend(blendPose[i], key.Blend);
        }
        lastPose = key;
        hasSample = true;
        dirty = transformsDirty = true;
    }

    private void SetToRest(SkinnedModel.Transform[] result)
    {
        for (int i = 0; i < result.Length; i++) result[i] = model.Nodes[i].Rest;
    }

    private void Apply(SampleTime time, SkinnedModel.Transform[] result)
    {
        foreach (var track in model.Clips[time.Clip].Tracks) track.Apply(time.Seconds, ref result[track.Node]);
    }

    private void BuildWorldTransforms()
    {
        if (!transformsDirty) return;
        for (int i = 0; i < world.Length; i++)
        {
            int parent = model.Nodes[i].Parent;
            Matrix4x4 local = pose[i].ToMatrix();
            world[i] = parent < 0 ? local : local * world[parent];
        }
        transformsDirty = false;
    }

    /// <summary>Returns a node's current transform in model space, including all its parents.</summary>
    public Matrix4x4 GetNodeTransform(int node)
    {
        CheckLive();
        PortableLibraryCompat.ThrowIfGreaterThanOrEqual((uint)node, (uint)world.Length);
        BuildWorldTransforms();
        return world[node];
    }

    /// <summary>Draws the current pose. Repeat draws reuse computed palettes and CPU fallback vertices.</summary>
    public void Draw(in Matrix4x4 world, in Matrix4x4 viewProjection, Vector4? tint = null)
        => DrawCore(0, model.PrimitiveCount, world, viewProjection, tint, null, null, true);

    /// <summary>Draws a CPU-skinned pose with world-space lighting and fog. Register with enableLighting.</summary>
    public void Draw(in Matrix4x4 world, in Matrix4x4 viewProjection, in MeshLighting3D lighting, Vector4? tint = null)
        => DrawCore(0, model.PrimitiveCount, world, viewProjection, tint, null, lighting, true);

    /// <summary>Draws a contiguous range of primitives in source order, for example a character's body or equipment.</summary>
    public void Draw(int firstPrimitive, int primitiveCount, in Matrix4x4 world, in Matrix4x4 viewProjection, Vector4? tint = null)
        => Draw(firstPrimitive, primitiveCount, world, viewProjection, tint, null);

    /// <summary>Draws a primitive range with a replacement diffuse image, preserving the rig and material's tint and cutout.</summary>
    public void Draw(int firstPrimitive, int primitiveCount, in Matrix4x4 world, in Matrix4x4 viewProjection,
        Vector4? tint, Image? textureOverride) => DrawCore(firstPrimitive, primitiveCount, world, viewProjection, tint, textureOverride, null, false);

    private void DrawCore(int firstPrimitive, int primitiveCount, in Matrix4x4 world, in Matrix4x4 viewProjection,
        Vector4? tint, Image? textureOverride, MeshLighting3D? lighting, bool sortBlended)
    {
        CheckLive();
        if (lighting.HasValue && !model.LightingEnabled) throw new InvalidOperationException("Register SkinnedModelModule with enableLighting.");
        PortableLibraryCompat.ThrowIfGreaterThan((uint)firstPrimitive, (uint)model.PrimitiveCount);
        PortableLibraryCompat.ThrowIfGreaterThan((uint)primitiveCount, (uint)(model.PrimitiveCount - firstPrimitive));
        if (primitiveCount == 0) return;
        if (dirty) PreparePose(create: false);
        Matrix4x4 transform = world * viewProjection;
        Vector4 color = tint ?? Vector4.One;
        int count = 0;
        for (int i = firstPrimitive; i < firstPrimitive + primitiveCount; i++)
        {
            if (sortBlended && model.Primitives[i].SortWeights != null)
            {
                Vector4 center = Vector4.Transform(centers[i], transform);
                blended[count++] = (center.W > 0 ? -center.Z / center.W : float.PositiveInfinity, i);
            }
            else Submit(i, world, viewProjection, transform, color, textureOverride, lighting);
        }
        PortableLibraryCompat.SortPrefix(blended, count);
        var order = blended.AsSpan(0, count);
        foreach (ref readonly var item in order) Submit(item.Index, world, viewProjection, transform, color, textureOverride, lighting);
    }

    private void Submit(int i, in Matrix4x4 world, in Matrix4x4 viewProjection, in Matrix4x4 transform,
        Vector4 color, Image? textureOverride, MeshLighting3D? lighting)
    {
        var primitive = model.Primitives[i];
        ref readonly var material = ref model.Materials[primitive.Material];
        Image image = textureOverride ?? material.Texture;
        if (primitive.GpuMesh != null)
            model.GpuDevice.DrawSkinnedMesh(primitive.GpuMesh, gpuPalettes.AsSpan(primitive.PaletteOffset, primitive.Joints.Length),
                transform, image, color * material.Tint, material.AlphaCutoff);
        else if (meshes[i] is LitMesh3D lit)
        {
            var mode = material.AlphaCutoff == MeshMaterial3D.Blended ? MeshAlphaMode.Blend : MeshAlphaMode.Mask;
            lit.Draw(world, viewProjection, new(image, color * material.Tint, mode, material.AlphaCutoff), lighting ?? MeshLighting3D.Unlit);
        }
        else model.DynamicDevice.DrawMesh(meshes[i], transform, image, color * material.Tint, material.AlphaCutoff);
    }

    private void PreparePose(bool create)
    {
        BuildWorldTransforms();
        for (int i = 0; i < model.Primitives.Length; i++)
        {
            var primitive = model.Primitives[i];
            if (primitive.GpuMesh != null)
            {
                var palette = gpuPalettes.AsSpan(primitive.PaletteOffset, primitive.Joints.Length);
                FillPalette(primitive.Joints, palette);
                if (primitive.SortWeights != null) centers[i] = PosedCenter(primitive.SortWeights, palette);
                continue;
            }
            FillPalette(primitive.Joints, skinMatrices);
            if (primitive.SortWeights != null) centers[i] = PosedCenter(primitive.SortWeights, skinMatrices);
            var skinned = Skin(primitive);
            if (create)
                meshes[i] = model.LightingEnabled ? new LitMesh3D(model.DynamicDevice, skinned, primitive.Indices) :
                    model.DynamicDevice.CreateDynamicMesh(skinned, primitive.Indices);
            else if (meshes[i] is LitMesh3D lit) lit.UpdateVertices(skinned);
            else model.DynamicDevice.UpdateMeshVertices(meshes[i], skinned);
        }
        dirty = false;
    }

    private static Vector4 PosedCenter(Vector4[] weights, ReadOnlySpan<Matrix4x4> palette)
    {
        Vector4 center = default;
        for (int j = 0; j < weights.Length; j++) center += Vector4.Transform(weights[j], PortableLibraryCompat.ReadAt(palette, j));
        return center;
    }

    private void FillPalette(SkinnedModel.Joint[] joints, Span<Matrix4x4> palette)
    {
        for (int j = 0; j < joints.Length; j++) palette[j] = joints[j].InverseBind * world[joints[j].Node];
    }

    private ReadOnlySpan<MeshVertex3D> Skin(SkinnedModel.Primitive primitive)
    {
        for (int j = 0; j < primitive.Joints.Length; j++)
        {
            ref readonly var skin = ref skinMatrices[j];
            rigid[j] = HasOrthonormalBasis(skin);
            normalMatrices[j] = !rigid[j] && Matrix4x4.Invert(skin, out var inverse) ? Matrix4x4.Transpose(inverse) : skin;
        }
        for (int i = 0; i < primitive.Vertices.Length; i++)
        {
            ref readonly MeshVertex3D source = ref primitive.Vertices[i];
            ref readonly var weights = ref primitive.Weights[i];
            int single = primitive.SingleJoints[i];
            if (single >= 0)
            {
                Vec3 transformed = Vec3.TransformNormal(source.Normal, normalMatrices[single]);
                vertices[i] = new(Vec3.Transform(source.Position, skinMatrices[single]),
                    rigid[single] ? transformed : Normalize(transformed), source.TexCoord, source.Color);
                continue;
            }
            Vec3 position = default, normal = default;
            Accumulate(source, weights.A, weights.Weights.X, ref position, ref normal);
            Accumulate(source, weights.B, weights.Weights.Y, ref position, ref normal);
            Accumulate(source, weights.C, weights.Weights.Z, ref position, ref normal);
            Accumulate(source, weights.D, weights.Weights.W, ref position, ref normal);
            vertices[i] = new(position, Normalize(normal), source.TexCoord, source.Color);
        }
        return vertices.AsSpan(0, primitive.Vertices.Length);
    }

    private static Vec3 Normalize(Vec3 normal)
    {
        float length = normal.LengthSquared();
        return length > 0 && float.IsFinite(length) ? normal / MathF.Sqrt(length) : normal;
    }

    private static bool HasOrthonormalBasis(in Matrix4x4 matrix)
    {
        Vec3 x = new(matrix.M11, matrix.M12, matrix.M13);
        Vec3 y = new(matrix.M21, matrix.M22, matrix.M23);
        Vec3 z = new(matrix.M31, matrix.M32, matrix.M33);
        const float epsilon = 0.00001f;
        return MathF.Abs(x.LengthSquared() - 1) <= epsilon && MathF.Abs(y.LengthSquared() - 1) <= epsilon &&
            MathF.Abs(z.LengthSquared() - 1) <= epsilon && MathF.Abs(Vec3.Dot(x, y)) <= epsilon &&
            MathF.Abs(Vec3.Dot(y, z)) <= epsilon && MathF.Abs(Vec3.Dot(z, x)) <= epsilon;
    }

    private void Accumulate(in MeshVertex3D source, int joint, float weight, ref Vec3 position, ref Vec3 normal)
    {
        if (weight == 0) return;
        position += Vec3.Transform(source.Position, skinMatrices[joint]) * weight;
        normal += Vec3.TransformNormal(source.Normal, normalMatrices[joint]) * weight;
    }

    private void CheckLive()
    {
        PortableLibraryCompat.ThrowIfDisposed(disposed, this);
        PortableLibraryCompat.ThrowIfDisposed(model.Disposed, model);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (meshes.Length == 0) return;
        DisposalBatch cleanup = new();
        foreach (var mesh in meshes) cleanup.Dispose(mesh);
        cleanup.ThrowIfFailed();
    }
}
