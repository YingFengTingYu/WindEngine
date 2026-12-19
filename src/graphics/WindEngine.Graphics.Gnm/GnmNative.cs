using System.Numerics;
using System.Runtime.InteropServices;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.Gnm;

[StructLayout(LayoutKind.Sequential)]
internal struct GnmVertex
{
    internal float X, Y, U, V, R, G, B, A;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GnmScissor(int Left, int Top, int Right, int Bottom);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GnmBinding(uint Kind, uint Slot, nint Resource);

// Keep the BC numbers in sync with wind_gnm.h.
internal enum GnmFormat
{
    Invalid = -1, Rgba8 = 0, Bc1 = 1, Bc2 = 2, Bc3 = 3, Bc4 = 4, Bc5 = 5, Bc6HUFloat = 6, Bc7 = 7, Bc6HSFloat = 8
}

internal static unsafe class GnmNative
{
    [DllImport("__Internal", EntryPoint = "wind_gnm_open_display", ExactSpelling = true)]
    internal static extern int Open(int width, int height, out nint device);

    [DllImport("__Internal", EntryPoint = "wind_gnm_close", ExactSpelling = true)]
    internal static extern int Close(nint device);

    [DllImport("__Internal", EntryPoint = "wind_gnm_direct_memory", ExactSpelling = true)]
    internal static extern int DirectMemory(out long capacity, out long largestFreeBlock);

    [DllImport("__Internal", EntryPoint = "wind_gnm_create_image", ExactSpelling = true)]
    internal static extern int CreateImage(nint device, int width, int height, out nint image);

    [DllImport("__Internal", EntryPoint = "wind_gnm_create_scene", ExactSpelling = true)]
    internal static extern int CreateScene(nint device, int width, int height, out nint image, out ulong resolveBytes);

    [DllImport("__Internal", EntryPoint = "wind_gnm_create_texture", ExactSpelling = true)]
    internal static extern int CreateTexture(nint device, int width, int height, GnmFormat format, byte* data,
        int byteCount, int* offsets, int levels, out nint image, out ulong storageBytes);

    [DllImport("__Internal", EntryPoint = "wind_gnm_free_image", ExactSpelling = true)]
    internal static extern int FreeImage(nint device, nint image);

    [DllImport("__Internal", EntryPoint = "wind_gnm_create_mesh", ExactSpelling = true)]
    internal static extern int CreateMesh(nint device, MeshVertex3D* vertices, int vertexCount,
        uint* indices, int indexCount, out nint mesh);

    [DllImport("__Internal", EntryPoint = "wind_gnm_create_skinned_mesh", ExactSpelling = true)]
    internal static extern int CreateSkinnedMesh(nint device, MeshVertex3D* vertices, int vertexCount,
        uint* indices, int indexCount, MeshSkinWeights* weights, int jointCount, out nint mesh);

    [DllImport("__Internal", EntryPoint = "wind_gnm_update_mesh", ExactSpelling = true)]
    internal static extern int UpdateMesh(nint device, nint mesh, MeshVertex3D* vertices, int vertexCount);

    [DllImport("__Internal", EntryPoint = "wind_gnm_free_mesh", ExactSpelling = true)]
    internal static extern int FreeMesh(nint device, nint mesh);

    [DllImport("__Internal", EntryPoint = "wind_gnm_draw_mesh", ExactSpelling = true)]
    internal static extern int DrawMesh(nint device, nint target, nint texture, nint mesh, float* constants);

    [DllImport("__Internal", EntryPoint = "wind_gnm_draw_skinned_mesh", ExactSpelling = true)]
    internal static extern int DrawSkinnedMesh(nint device, nint target, nint texture, nint mesh, float* constants,
        Matrix4x4* palette, int jointCount);

    [DllImport("__Internal", EntryPoint = "wind_gnm_draw_instances", ExactSpelling = true)]
    internal static extern int DrawInstances(nint device, nint target, nint texture, nint mesh, float* constants,
        Matrix4x4* worlds, int instanceCount);

    [DllImport("__Internal", EntryPoint = "wind_gnm_clear_depth", ExactSpelling = true)]
    internal static extern int ClearDepth(nint device, nint target, nint white, float depth);

    [DllImport("__Internal", EntryPoint = "wind_gnm_create_buffer", ExactSpelling = true)]
    internal static extern int CreateBuffer(nint device, int size, out nint buffer);

    [DllImport("__Internal", EntryPoint = "wind_gnm_create_compute", ExactSpelling = true)]
    internal static extern int CreateCompute(nint device, byte* data, int size, out nint program);

    [DllImport("__Internal", EntryPoint = "wind_gnm_free_buffer", ExactSpelling = true)]
    internal static extern int FreeBuffer(nint device, nint buffer);

    [DllImport("__Internal", EntryPoint = "wind_gnm_transfer_buffer", ExactSpelling = true)]
    internal static extern int TransferBuffer(nint device, nint buffer, byte* data, int size, int write);

    [DllImport("__Internal", EntryPoint = "wind_gnm_dispatch", ExactSpelling = true)]
    internal static extern int Dispatch(nint device, nint program, GnmBinding* bindings, int count, uint x, uint y, uint z);

    [DllImport("__Internal", EntryPoint = "wind_gnm_map", ExactSpelling = true)]
    internal static extern int Map(nint device, nint image, out nint address, out int pitch);

    [DllImport("__Internal", EntryPoint = "wind_gnm_create_program", ExactSpelling = true)]
    internal static extern int CreateProgram(nint device, byte* vs, int vsLength, byte* ps, int psLength, out nint program);

    [DllImport("__Internal", EntryPoint = "wind_gnm_free_program", ExactSpelling = true)]
    internal static extern int FreeProgram(nint device, nint program);

    [DllImport("__Internal", EntryPoint = "wind_gnm_draw_material", ExactSpelling = true)]
    internal static extern int DrawMaterial(nint device, nint target, nint source, GnmVertex* vertices, int count,
        int mode, int linear, nint program, float* constants, int constantBytes, GnmScissor* scissor, nint detail, nint second);

    [DllImport("__Internal", EntryPoint = "wind_gnm_present", ExactSpelling = true)]
    internal static extern int Present(nint device);

    internal static void Check(int status, string operation)
    {
        if (status == 0) return;
        string cause = status switch
        {
            -1 => "invalid draw or image arguments",
            -2 => "allocation failed",
            -3 => "GPU fence timed out",
            -4 => "VideoOut flip timed out",
            -5 => "invalid initial command buffer",
            -6 => "GPU address is out of range",
            -7 => "unexpected displayed buffer",
            _ => "platform error"
        };
        throw new InvalidOperationException($"GNM {operation} failed with 0x{status:X8} ({cause}).");
    }
}
