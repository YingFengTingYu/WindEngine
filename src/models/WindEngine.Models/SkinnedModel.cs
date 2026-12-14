using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine;

/// <summary>Shared bind geometry, skeleton, clip tracks and materials. Retain the resource lease while using its instances.</summary>
public sealed class SkinnedModel : IDisposable
{
    internal record struct Transform(Vec3 Translation, Quaternion Rotation, Vec3 Scale)
    {
        public readonly Matrix4x4 ToMatrix() => Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateFromQuaternion(Rotation) *
            Matrix4x4.CreateTranslation(Translation);

        public readonly Transform Blend(in Transform other, float amount) =>
            new(Vec3.Lerp(Translation, other.Translation, amount), Quaternion.Slerp(Rotation, other.Rotation, amount),
                Vec3.Lerp(Scale, other.Scale, amount));
    }

    internal readonly record struct Node(string Name, int Parent, Transform Rest);
    internal readonly record struct Joint(int Node, Matrix4x4 InverseBind);
    internal sealed class Primitive(int material, Joint[] joints, MeshVertex3D[] vertices, MeshSkinWeights[] weights, uint[] indices)
    {
        internal readonly int Material = material;
        internal readonly Joint[] Joints = joints;
        internal MeshVertex3D[] Vertices = vertices;
        internal MeshSkinWeights[] Weights = weights;
        internal uint[] Indices = indices;
        internal int[] SingleJoints;
        internal IStaticMesh GpuMesh;
        internal int PaletteOffset;
        internal Vector4[] SortWeights;

        // A weighted sum of joint-transformed centroids gives the animated primitive center
        // after its bind vertices have been released by GPU skinning.
        internal void PrepareSortWeights()
        {
            SortWeights = new Vector4[Joints.Length];
            for (int i = 0; i < Vertices.Length; i++)
            {
                var point = new Vector4(Vertices[i].Position, 1f) / Vertices.Length;
                ref readonly var skin = ref Weights[i];
                SortWeights[skin.A] += point * skin.Weights.X;
                SortWeights[skin.B] += point * skin.Weights.Y;
                SortWeights[skin.C] += point * skin.Weights.Z;
                SortWeights[skin.D] += point * skin.Weights.W;
            }
        }

        internal void Prepare(ISkinnedMeshDevice gpu, IDynamicMeshDevice dynamicDevice)
        {
            if (gpu != null && Joints.Length <= gpu.MaxSkinJoints)
            {
                try
                {
                    GpuMesh = gpu.CreateSkinnedMesh(Vertices, Indices, Weights, Joints.Length) ??
                        throw new InvalidOperationException("The graphics device returned an empty skinned mesh handle.");
                }
                catch (NotSupportedException) when (dynamicDevice != null)
                {
                    // A driver can reject a vertex format or shader variant even within its advertised joint limit.
                }
                if (GpuMesh != null)
                {
                    Vertices = [];
                    Weights = [];
                    Indices = [];
                    return;
                }
            }
            if (dynamicDevice == null) throw new NotSupportedException($"This device cannot skin a primitive with {Joints.Length} joints.");
            SingleJoints = new int[Weights.Length];
            for (int i = 0; i < Weights.Length; i++)
            {
                ref readonly var skin = ref Weights[i];
                Vector4 w = skin.Weights;
                int influences = (w.X > 0 ? 1 : 0) + (w.Y > 0 ? 1 : 0) + (w.Z > 0 ? 1 : 0) + (w.W > 0 ? 1 : 0);
                SingleJoints[i] = influences == 1 ? (w.X > 0 ? skin.A : w.Y > 0 ? skin.B : w.Z > 0 ? skin.C : skin.D) : -1;
            }
        }
    }
    internal readonly record struct Material(Image Texture, Vector4 Tint, float AlphaCutoff);
    internal sealed record Clip(string Name, float Duration, Track[] Tracks);
    internal enum Property : byte { Translation, Rotation, Scale }

    internal sealed record Track(int Node, Property Property, bool Step, float[] Times, Vector4[] Values)
    {
        public void Apply(float time, ref Transform pose)
        {
            int low = 0, high = Times.Length;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (time < Times[mid]) high = mid;
                else low = mid + 1;
            }
            int start = Math.Max(0, low - 1);
            Vector4 value = Values[start];
            bool interpolate = !Step && low > 0 && low < Times.Length && time > Times[start];
            float amount = interpolate ? (time - Times[start]) / (Times[low] - Times[start]) : 0f;
            if (Property == Property.Rotation)
            {
                var rotation = new Quaternion(value.X, value.Y, value.Z, value.W);
                if (interpolate)
                {
                    Vector4 end = Values[low];
                    rotation = Quaternion.Slerp(rotation, new(end.X, end.Y, end.Z, end.W), amount);
                }
                pose.Rotation = rotation;
            }
            else
            {
                if (interpolate) value = Vector4.Lerp(value, Values[low], amount);
                Vec3 vector = new(value.X, value.Y, value.Z);
                if (Property == Property.Translation) pose.Translation = vector;
                else pose.Scale = vector;
            }
        }
    }

    internal readonly IDynamicMeshDevice DynamicDevice;
    internal readonly ISkinnedMeshDevice GpuDevice;
    internal readonly int BlendedCount;
    internal readonly bool LightingEnabled;
    internal readonly int GpuPaletteLength;
    internal readonly Node[] Nodes;
    internal readonly Material[] Materials;
    internal readonly Primitive[] Primitives;
    internal readonly Clip[] Clips;
    internal bool Disposed { get; private set; }

    internal SkinnedModel(IStaticMeshDevice device, Node[] nodes, Material[] materials, Primitive[] primitives, Clip[] clips, bool enableLighting = false)
    {
        LightingEnabled = enableLighting;
        if (enableLighting && device is not IDynamicMeshDevice) throw new NotSupportedException("Lit skinning requires a dynamic mesh device.");
        DynamicDevice = device as IDynamicMeshDevice;
        GpuDevice = device as ISkinnedMeshDevice;
        Nodes = nodes;
        Materials = materials;
        Primitives = primitives;
        Clips = clips;
        try
        {
            foreach (var primitive in primitives)
            {
                if (materials[primitive.Material].AlphaCutoff == MeshMaterial3D.Blended)
                {
                    primitive.PrepareSortWeights();
                    BlendedCount++;
                }
                primitive.Prepare(enableLighting ? null : GpuDevice, DynamicDevice);
                if (primitive.GpuMesh == null) continue;
                primitive.PaletteOffset = GpuPaletteLength;
                GpuPaletteLength = checked(GpuPaletteLength + primitive.Joints.Length);
                GpuPrimitiveCount++;
            }
        }
        catch (Exception error) { throw DisposalBatch.Preserve(error, Dispose); }
    }

    public int NodeCount => Nodes.Length;
    public int PrimitiveCount => Primitives.Length;
    /// <summary>Number of primitives that share one immutable GPU skin mesh across all instances.</summary>
    public int GpuPrimitiveCount { get; }
    public int ClipCount => Clips.Length;
    public string GetNodeName(int index) => Nodes[index].Name;
    public string GetClipName(int index) => Clips[index].Name;
    public float GetClipDuration(int index) => Clips[index].Duration;

    /// <summary>Returns the clip's index or -1 when the name is absent. Cache the index when starting playback.</summary>
    public int GetClipIndex(string name)
    {
        for (int i = 0; i < Clips.Length; i++)
            if (string.Equals(Clips[i].Name, name, StringComparison.Ordinal)) return i;
        return -1;
    }

    /// <summary>Creates an independent rest pose, sharing uploaded GPU geometry. CPU fallback primitives own dynamic buffers per instance.</summary>
    public SkinnedModelInstance CreateInstance()
    {
        PortableLibraryCompat.ThrowIfDisposed(Disposed, this);
        return new(this);
    }

    public void Dispose()
    {
        if (Disposed) return;
        Disposed = true;
        DisposalBatch cleanup = new();
        foreach (var primitive in Primitives) cleanup.Dispose(primitive.GpuMesh);
        cleanup.ThrowIfFailed();
    }
}
