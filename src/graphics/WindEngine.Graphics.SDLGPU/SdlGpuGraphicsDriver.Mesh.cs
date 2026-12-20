using System.Numerics;
using System.Runtime.InteropServices;
using SDL;
using static SDL.SDL3;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.SDLGPU
{
    public sealed unsafe partial class SdlGpuGraphicsDriver : IDynamicMeshDevice, ISkinnedMeshDevice
    {
        private SDL_GPUBuffer* instanceBuffer;
        private readonly HashSet<SdlGpuMesh> meshes = [];

        private sealed class SdlGpuMesh(SdlGpuGraphicsDriver owner, int vertices, int indices, bool dynamic, int joints) : IStaticMesh
        {
            internal SdlGpuGraphicsDriver Owner => owner;
            internal readonly int VertexCount = vertices;
            internal readonly int IndexCount = indices;
            internal readonly bool Dynamic = dynamic;
            internal readonly int JointCount = joints;
            internal SDL_GPUBuffer* Vertices;
            internal SDL_GPUBuffer* Indices;
            internal SDL_GPUBuffer* Weights;
            internal GraphicsMemory.BufferAllocation Allocation;

            public void Dispose()
            {
                if (!owner.meshes.Remove(this))
                {
                    return;
                }

                if (Vertices != null)
                {
                    SDL_ReleaseGPUBuffer(owner.Device, Vertices);
                }

                if (Indices != null)
                {
                    SDL_ReleaseGPUBuffer(owner.Device, Indices);
                }

                if (Weights != null)
                {
                    SDL_ReleaseGPUBuffer(owner.Device, Weights);
                }

                Allocation.Release();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private readonly record struct MeshConstants(Matrix4x4 Transform, Vector4 Tint, Vector4 UvOffsetScale, Vector4 Sampling);

        public int MaxSkinJoints => 256;
        public int MaxInstancesPerDraw => 256;

        public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
            => CreateGeometry(vertices, indices, false, default, 0);

        public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
            => CreateGeometry(vertices, indices, true, default, 0);

        public IStaticMesh CreateSkinnedMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
            ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
        {
            MeshSkinWeights.Validate(vertices, indices, weights, jointCount, MaxSkinJoints);
            return CreateGeometry(vertices, indices, false, weights, jointCount);
        }

        private IStaticMesh CreateGeometry(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, bool dynamic,
            ReadOnlySpan<MeshSkinWeights> weights, int joints)
        {
            CheckThread();
            if (joints == 0)
            {
                MeshVertex3D.Validate(vertices, indices);
            }

            SdlGpuMesh mesh = new(this, vertices.Length, indices.Length, dynamic, joints);
            meshes.Add(mesh);
            try
            {
                mesh.Vertices = CreateBuffer(SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_VERTEX, checked(vertices.Length * sizeof(MeshVertex3D)));
                mesh.Indices = CreateBuffer(SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_INDEX, checked(indices.Length * sizeof(uint)));
                UploadBuffer(mesh.Vertices, MemoryMarshal.AsBytes(vertices));
                UploadBuffer(mesh.Indices, MemoryMarshal.AsBytes(indices));
                if (joints != 0)
                {
                    mesh.Weights = CreateBuffer(SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_VERTEX, checked(weights.Length * sizeof(MeshSkinWeights)));
                    UploadBuffer(mesh.Weights, MemoryMarshal.AsBytes(weights));
                }
                mesh.Allocation = RenderDevice.Memory.TrackMesh(vertices.Length, indices.Length, joints != 0);
                return mesh;
            }
            catch { mesh.Dispose(); throw; }
        }

        private SdlGpuMesh RequireMesh(IStaticMesh mesh)
        {
            CheckThread();
            if (mesh is not SdlGpuMesh geometry || geometry.Owner != this)
            {
                throw new ArgumentException("Expected geometry from this device.", nameof(mesh));
            }

            ObjectDisposedException.ThrowIf(!meshes.Contains(geometry), geometry);
            return geometry;
        }

        public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices)
        {
            SdlGpuMesh geometry = RequireMesh(mesh);
            if (!geometry.Dynamic || geometry.VertexCount != vertices.Length)
            {
                throw new ArgumentException("Expected a matching dynamic mesh.", nameof(mesh));
            }

            UploadBuffer(geometry.Vertices, MemoryMarshal.AsBytes(vertices), cycle: true);
        }

        public void ClearDepth(float depth = 1f)
        {
            CheckThread();
            if (!(depth >= 0 && depth <= 1))
            {
                throw new ArgumentOutOfRangeException(nameof(depth));
            }

            FlushDraws();
            SDL_EndGPURenderPass(BeginPass(depth: true, clearDepth: depth));
        }

        public void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0)
            => DrawGeometry(mesh, worldViewProjection, texture, tint, alphaCutoff, default, default);

        public void DrawInstances(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> worlds, in Matrix4x4 viewProjection, Image? texture,
            Vector4 tint, float alphaCutoff = 0)
        {
            while (!worlds.IsEmpty)
            {
                int count = Math.Min(worlds.Length, MaxInstancesPerDraw);
                DrawGeometry(mesh, viewProjection, texture, tint, alphaCutoff, default, worlds[..count]);
                worlds = worlds[count..];
            }
        }

        public void DrawSkinnedMesh(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette, in Matrix4x4 worldViewProjection,
            Image? texture, Vector4 tint, float alphaCutoff = 0)
        {
            if (palette.IsEmpty)
            {
                throw new ArgumentException("A skinned draw requires a joint palette.", nameof(palette));
            }

            DrawGeometry(mesh, worldViewProjection, texture, tint, alphaCutoff, palette, default);
        }

        private void DrawGeometry(IStaticMesh mesh, in Matrix4x4 transform, Image texture, Vector4 tint, float cutoff,
            ReadOnlySpan<Matrix4x4> palette, ReadOnlySpan<Matrix4x4> instances)
        {
            SdlGpuMesh geometry = RequireMesh(mesh);
            MeshSkinWeights.ValidatePalette(palette, geometry.JointCount);
            if (!MeshMaterial3D.IsValidThreshold(cutoff))
            {
                throw new ArgumentOutOfRangeException(nameof(cutoff));
            }

            texture ??= Context.WhiteImage;
            SDL_GPUTextureSamplerBinding sample = Sample(texture, mesh: true);
            FlushDraws();
            SdlGpuLayout layout = !palette.IsEmpty ? SdlGpuLayout.SkinnedMesh :
                instances.IsEmpty ? SdlGpuLayout.Mesh : SdlGpuLayout.InstancedMesh;
            SDL_GPUGraphicsPipeline* pipeline = Pipeline(layout, cutoff == MeshMaterial3D.Blended ? 0 : -1);
            float dx = 1f / texture.TextureWidth, dy = 1f / texture.TextureHeight;
            Vector4 region = new(texture.TextureX * dx, texture.TextureY * dy, texture.PixelWidth * dx, texture.PixelHeight * dy);
            MeshConstants state = new(transform, tint, region,
                new(cutoff, dx * .5f, dy * .5f, region == new Vector4(0, 0, 1, 1) ? 0 : 1));
            SDL_PushGPUVertexUniformData(Commands, 0, (nint)(&state), (uint)sizeof(MeshConstants));
            SDL_PushGPUFragmentUniformData(Commands, 0, (nint)(&state), (uint)sizeof(MeshConstants));
            if (!palette.IsEmpty)
            {
                fixed (Matrix4x4* data = palette)
                    SDL_PushGPUVertexUniformData(Commands, 1, (nint)data, (uint)(palette.Length * sizeof(Matrix4x4)));
            }
            if (!instances.IsEmpty)
            {
                // A per-instance stream keeps SV_InstanceID base-instance emulation out of the shader bindings.
                if (instanceBuffer == null)
                {
                    instanceBuffer = CreateBuffer(SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_VERTEX, MaxInstancesPerDraw * sizeof(Matrix4x4));
                }

                UploadBuffer(instanceBuffer, MemoryMarshal.AsBytes(instances), cycle: true);
            }
            SDL_GPUBufferBinding* streams = stackalloc SDL_GPUBufferBinding[2];
            streams[0] = new() { buffer = geometry.Vertices };
            streams[1] = new() { buffer = instances.IsEmpty ? geometry.Weights : instanceBuffer };
            SDL_GPUBufferBinding indices = new() { buffer = geometry.Indices };
            SDL_GPURenderPass* pass = BeginPass(depth: true);
            SDL_BindGPUGraphicsPipeline(pass, pipeline);
            SDL_BindGPUVertexBuffers(pass, 0, streams, layout == SdlGpuLayout.Mesh ? 1u : 2u);
            SDL_BindGPUIndexBuffer(pass, &indices, SDL_GPUIndexElementSize.SDL_GPU_INDEXELEMENTSIZE_32BIT);
            SDL_BindGPUFragmentSamplers(pass, 0, &sample, 1);
            SDL_DrawGPUIndexedPrimitives(pass, (uint)geometry.IndexCount, (uint)Math.Max(1, instances.Length), 0, 0, 0);
            SDL_EndGPURenderPass(pass);
        }
    }
}
