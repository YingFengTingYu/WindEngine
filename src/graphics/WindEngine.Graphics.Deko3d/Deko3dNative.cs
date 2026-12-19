using WindEngine.Graphics.Rendering;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Deko3d
{
    internal static unsafe class Deko3dNative
    {
        private const string Library = "__Internal";
        [DllImport(Library, EntryPoint = "wind_dk_init")]
        internal static extern int Initialize(int width, int height);
        [DllImport(Library, EntryPoint = "wind_dk_mesh_create")]
        internal static extern nint CreateMesh(MeshVertex3D* vertices, uint bytes, uint* indices, uint count);
        [DllImport(Library, EntryPoint = "wind_dk_mesh_create_skinned")]
        internal static extern nint CreateSkinnedMesh(void* vertices, uint bytes, uint* indices, uint count, uint joints);
        [DllImport(Library, EntryPoint = "wind_dk_mesh_update")]
        internal static extern int UpdateMesh(nint mesh, MeshVertex3D* vertices, uint bytes);
        [DllImport(Library, EntryPoint = "wind_dk_mesh_destroy")]
        internal static extern void DestroyMesh(nint mesh);
        [DllImport(Library, EntryPoint = "wind_dk_draw_mesh")]
        internal static extern int DrawMesh(nint mesh, nint texture, float* constants);
        [DllImport(Library, EntryPoint = "wind_dk_draw_mesh_instances")]
        internal static extern int DrawInstances(nint mesh, nint texture, float* constants, System.Numerics.Matrix4x4* worlds, uint count);
        [DllImport(Library, EntryPoint = "wind_dk_draw_mesh_skinned")]
        internal static extern int DrawSkinnedMesh(nint mesh, nint texture, float* constants, System.Numerics.Matrix4x4* palette, uint joints);
        [DllImport(Library, EntryPoint = "wind_dk_clear_depth")]
        internal static extern int ClearDepth(float depth);
        [DllImport(Library, EntryPoint = "wind_dk_shutdown")]
        internal static extern void Shutdown();
        [DllImport(Library, EntryPoint = "wind_dk_texture_create")]
        internal static extern nint CreateTexture(int width, int height, uint format, int renderTarget, int levels);
        [DllImport(Library, EntryPoint = "wind_dk_texture_format_supported")]
        internal static extern int SupportsTextureFormat(uint format);
        [DllImport(Library, EntryPoint = "wind_dk_texture_destroy")]
        internal static extern void DestroyTexture(nint texture);
        [DllImport(Library, EntryPoint = "wind_dk_texture_upload")]
        internal static extern int UploadTexture(nint texture, int x, int y, int width, int height, void* data, int size, uint format, uint rowPitch, int level);
        [DllImport(Library, EntryPoint = "wind_dk_texture_read")]
        internal static extern int ReadTexture(nint texture, void* data, int size);
        [DllImport(Library, EntryPoint = "wind_dk_target")]
        internal static extern void SetTarget(nint texture);
        [DllImport(Library, EntryPoint = "wind_dk_resolve_target")]
        internal static extern void ResolveTarget();
        [DllImport(Library, EntryPoint = "wind_dk_targets")]
        internal static extern void SetTargets(nint* textures, int count);
        [DllImport(Library, EntryPoint = "wind_dk_draw_textures")]
        internal static extern void DrawTextures(nint texture, nint program, int primitive, int first, int count, int blendMode, float* constants, nint* samples, int sampleCount);
        [DllImport(Library, EntryPoint = "wind_dk_clear")]
        internal static extern void Clear(float red, float green, float blue, float alpha);
        [DllImport(Library, EntryPoint = "wind_dk_scissor")]
        internal static extern void Scissor(int x, int y, int width, int height);
        [DllImport(Library, EntryPoint = "wind_dk_vertices")]
        internal static extern int UploadVertices(void* vertices, int size);
        [DllImport(Library, EntryPoint = "wind_dk_draw")]
        internal static extern void Draw(nint texture, nint program, int primitive, int first, int count, int blendMode, float* constants);
        [DllImport(Library, EntryPoint = "wind_dk_program_create")]
        internal static extern nint CreateProgram(void* vertex, int vertexSize, void* fragment, int fragmentSize);
        [DllImport(Library, EntryPoint = "wind_dk_program_destroy")]
        internal static extern void DestroyProgram(nint program);
        [DllImport(Library, EntryPoint = "wind_dk_compute_program_create")]
        internal static extern nint CreateComputeProgram(void* data, int size);
        [DllImport(Library, EntryPoint = "wind_dk_compute_program_destroy")]
        internal static extern void DestroyComputeProgram(nint program);
        [DllImport(Library, EntryPoint = "wind_dk_compute_buffer_create")]
        internal static extern nint CreateComputeBuffer(uint size, int uniform);
        [DllImport(Library, EntryPoint = "wind_dk_compute_buffer_destroy")]
        internal static extern void DestroyComputeBuffer(nint buffer);
        [DllImport(Library, EntryPoint = "wind_dk_compute_buffer_transfer")]
        internal static extern int TransferComputeBuffer(nint buffer, void* data, uint size, int write);
        [DllImport(Library, EntryPoint = "wind_dk_storage_image_create")]
        internal static extern nint CreateStorageImage(int width, int height);
        [DllImport(Library, EntryPoint = "wind_dk_compute_dispatch")]
        internal static extern int DispatchCompute(nint program, ComputeBinding* bindings, uint count, uint x, uint y, uint z);

        [StructLayout(LayoutKind.Sequential)]
        internal struct ComputeBinding
        {
            public uint Kind;
            public uint Slot;
            public nint Resource;
        }
    }
}
