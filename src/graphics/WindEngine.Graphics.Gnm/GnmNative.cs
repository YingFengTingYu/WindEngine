using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Gnm;

[StructLayout(LayoutKind.Sequential)]
internal struct GnmVertex
{
    internal float X, Y, U, V, R, G, B, A;
}

internal static unsafe class GnmNative
{
    [DllImport("__Internal", EntryPoint = "wind_gnm_open", ExactSpelling = true)]
    internal static extern int Open(out nint device);

    [DllImport("__Internal", EntryPoint = "wind_gnm_close", ExactSpelling = true)]
    internal static extern int Close(nint device);

    [DllImport("__Internal", EntryPoint = "wind_gnm_create_image", ExactSpelling = true)]
    internal static extern int CreateImage(nint device, int width, int height, out nint image);

    [DllImport("__Internal", EntryPoint = "wind_gnm_free_image", ExactSpelling = true)]
    internal static extern int FreeImage(nint device, nint image);

    [DllImport("__Internal", EntryPoint = "wind_gnm_map", ExactSpelling = true)]
    internal static extern int Map(nint device, nint image, out nint address, out int pitch);

    [DllImport("__Internal", EntryPoint = "wind_gnm_draw", ExactSpelling = true)]
    internal static extern int Draw(nint device, nint target, nint source, GnmVertex* vertices, int count, int mode, int linear);

    [DllImport("__Internal", EntryPoint = "wind_gnm_create_program", ExactSpelling = true)]
    internal static extern int CreateProgram(nint device, byte* vs, int vsLength, byte* ps, int psLength, out nint program);

    [DllImport("__Internal", EntryPoint = "wind_gnm_free_program", ExactSpelling = true)]
    internal static extern int FreeProgram(nint device, nint program);

    [DllImport("__Internal", EntryPoint = "wind_gnm_draw_effect", ExactSpelling = true)]
    internal static extern int DrawEffect(nint device, nint target, nint source, GnmVertex* vertices, int count,
        int mode, int linear, nint program, float* constants, int constantBytes);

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
