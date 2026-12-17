using System.Runtime.InteropServices;

namespace WindEngine.Graphics.OpenGL.Bindings;

public sealed unsafe partial class OpenGLApi
{
    public uint ContextVersion { get; }
    public bool FixedFunction { get; }
    internal bool HasFramebuffers { get; }
    internal bool HasFixedBuffers { get; }

    /// <summary>Use with a desktop compatibility or ES 1.x context where old entry points exist.</summary>
    public static OpenGLApi GetFixedFunctionApi(Func<string, nint> getProcAddress) => new(getProcAddress, true);

    private static bool OptionalEntryMissing(Exception error) =>
        error is MissingMethodException or EntryPointNotFoundException or NotSupportedException;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ArrayPointer(int components, uint type, int stride, void* data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void BlendFunction(GLEnum source, GLEnum destination);

    private GlProc09 enableArray;
    private ArrayPointer positionPointer, colorPointer, texturePointer;
    private BlendFunction fixedBlend;

    private void LoadClientArrays()
    {
        enableArray = BindGlProc09(Resolve("glEnableClientState"));
#if WINDENGINE_WINDOWS_LEGACY
        positionPointer = BindWin32<ArrayPointer>(Resolve("glVertexPointer"));
        colorPointer = BindWin32<ArrayPointer>(Resolve("glColorPointer"));
        texturePointer = BindWin32<ArrayPointer>(Resolve("glTexCoordPointer"));
        fixedBlend = BindWin32<BlendFunction>(Resolve("glBlendFunc"));
#else
        positionPointer = Marshal.GetDelegateForFunctionPointer<ArrayPointer>(Resolve("glVertexPointer"));
        colorPointer = Marshal.GetDelegateForFunctionPointer<ArrayPointer>(Resolve("glColorPointer"));
        texturePointer = Marshal.GetDelegateForFunctionPointer<ArrayPointer>(Resolve("glTexCoordPointer"));
        fixedBlend = Marshal.GetDelegateForFunctionPointer<BlendFunction>(Resolve("glBlendFunc"));
#endif
    }

    // The driver computes clip coordinates on the CPU. The default identity matrices,
    // texture unit zero and MODULATE combine premultiplied texels with the vertex color.
    internal void SetClientArrays(byte* data, int stride)
    {
        enableArray(0x8074); // GL_VERTEX_ARRAY
        enableArray(0x8076); // GL_COLOR_ARRAY
        enableArray(0x8078); // GL_TEXTURE_COORD_ARRAY
        positionPointer(2, 0x1406, stride, data);
        texturePointer(2, 0x1406, stride, data + 8);
        colorPointer(4, 0x1401, stride, data + 16);
    }
}
