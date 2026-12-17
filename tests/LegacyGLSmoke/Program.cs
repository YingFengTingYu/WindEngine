using System.Runtime.InteropServices;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.OpenGL.Bindings;
using WindEngine.Graphics.Rendering;
using WindEngine.Textures;

internal sealed unsafe class Program : IGraphicsDriverHost
{
    public nint WindowHandle => 0;
    public int BackBufferWidth => 64;
    public int BackBufferHeight => 32;
    public int DisplayWidth => BackBufferWidth;
    public int DisplayHeight => BackBufferHeight;
    public bool IsFullScreen => false;
    public bool IsRenderThread => true;
    public void InvokeOnRenderThread(Action action) => action();
    public T InvokeOnRenderThread<T>(Func<T> action) => action();
    public void SetPreferredWindowSize(int width, int height) { }
    public void SetFullScreen(bool fullScreen) { }
    public void ToggleFullScreen() { }

    [DllImport("libEGL", EntryPoint = "eglCreatePbufferSurface")]
    private static extern nint Pbuffer(nint display, nint config, int* attributes);
    [DllImport("libEGL", EntryPoint = "eglBindAPI")]
    private static extern int BindApi(uint api);

    // Expose only individual DXT extensions for ES 1.1, and none for ES 1.0.
    private static bool simulate11;
    [UnmanagedCallersOnly]
    private static byte* SimulatedVersion(uint name)
    {
        ReadOnlySpan<byte> value = (StringName)name switch
        {
            StringName.Version => simulate11 ? "OpenGL ES-CM 1.1"u8 : "OpenGL ES-CM 1.0"u8,
            StringName.Extensions when simulate11 =>
                "GL_EXT_texture_compression_dxt1 GL_ANGLE_texture_compression_dxt3 GL_ANGLE_texture_compression_dxt5"u8,
            _ => "\0"u8
        };
        fixed (byte* bytes = value) return bytes;
    }

    private static void Main(string[] args)
    {
        bool es = !args.Contains("--desktop");
        var egl = NativeLibrary.Load(OperatingSystem.IsWindows() ? "libEGL.dll" : "libEGL.so.1");
        NativeLibrary.SetDllImportResolver(typeof(Program).Assembly, (name, _, _) => name == "libEGL" ? egl : 0);
        NativeLibrary.SetDllImportResolver(typeof(EglNative).Assembly, (name, _, _) => name == "libEGL" ? egl : 0);
        nint display = EglNative.GetDisplay(0);
        if (EglNative.Initialize(display, out _, out _) == 0) throw new Exception("eglInitialize failed.");
        nint surface = 0, context = 0;
        try
        {
            if (BindApi(es ? 0x30A0u : 0x30A2u) == 0) throw new Exception("eglBindAPI failed.");
            const int end = 0x3038;
            int* attributes = stackalloc int[] { 0x3033, 1, 0x3040, es ? 1 : 8, 0x3024, 8, 0x3023, 8, 0x3022, 8, 0x3021, 8, end };
            nint config;
            int count;
            if (EglNative.ChooseConfig(display, attributes, &config, 1, &count) == 0 || count == 0)
                throw new Exception("EGL pbuffer unavailable.");
            int* size = stackalloc int[] { 0x3057, 64, 0x3056, 32, end };
            surface = Pbuffer(display, config, size);
            int* version = stackalloc int[] { 0x3098, 1, end };
            context = EglNative.CreateContext(display, config, 0, es ? version : null);
            if (surface == 0 || context == 0 || EglNative.MakeCurrent(display, surface, surface, context) == 0)
                throw new Exception($"EGL context failed, 0x{EglNative.GetError():x}.");

            bool es10 = args.Contains("--es10");
            simulate11 = !es && args.Contains("--es11");
            bool simulate = es10 || simulate11;
            bool minimum = es10 || args.Contains("--minimum");
            nint Resolve(string name)
            {
                // Exercise client arrays and the CPU readback mirror even when Mesa exports extensions.
                if (simulate && name == "glGetString") return (nint)(delegate* unmanaged<uint, byte*>)&SimulatedVersion;
                if (minimum && (name.Contains("Buffer", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Shader") || name == "glCompressedTexImage2D"))
                    return 0;
                return EglNative.GetProcAddress(name);
            }
            using var gl = OpenGLApi.GetApi(Resolve);
            Console.WriteLine((simulate ? "Simulated " : "") + gl.GetStringS(StringName.Version));
            using var render = new RenderContext(es || simulate ? new OpenGLESGraphicsDriver(new Program(), gl) :
                new OpenGLGraphicsDriver(new Program(), gl));
            if (minimum && (render.Capabilities.Targets.RenderToTexture ||
                render.Capabilities.Geometry.Submission != GeometrySubmission.ClientArrays))
                throw new Exception("Minimum path was not selected.");
            if (es10 && render.Capabilities.QueryTexture(5, 3) != new TextureAllocation(FeatureSupport.Emulated, 8, 4))
                throw new Exception("ES 1.0 requires POT texture padding.");
            if (simulate11)
            {
                foreach (var format in new[] { "bc1", "bc2", "bc3" })
                {
                    var caps = render.Capabilities;
                    var plan = caps.QueryTextureFormat(format, 8, 8, 4);
                    if (minimum ? plan.Encoding != "rgba8888" : plan.Support != FeatureSupport.Native)
                        throw new Exception($"Wrong ES 1.1 upload plan for {format}: {plan}");
                    if (caps.QueryTextureFormat(format, 8, 8, 2).Levels != 1 ||
                        caps.QueryTextureFormat(format, 12, 8).Support == FeatureSupport.Native)
                        throw new Exception("Invalid fixed-function mip or NPOT support.");
                }
            }
            if (!simulate)
            {
                var uploader = (IAssetTextureDriver)render.GraphicsDriver;
                foreach (var format in new[] { "bc1", "bc2", "bc3", "etc1" })
                {
                    int bytes = format is "bc1" or "etc1" ? 8 : 16;
                    AssetMip[] level = [new(4, 4, 0, bytes, bytes)];
                    if (!uploader.SupportsAssetTexture(format, level)) continue;
                    if (minimum) throw new Exception("Compressed upload entry point is absent.");
                    using var image = uploader.CreateAssetTexture(format, level, new byte[bytes]);
                    Console.WriteLine($"PASS native {format} upload");
                }
            }
            MemoryReadback.Run(render);
            LegacyReadback.Run(render);
            if (render.GraphicsDriver is OpenGLGraphicsDriver driver) driver.Present();
            if (!render.Capabilities.Targets.RenderToTexture)
            {
                int* pixel = stackalloc int[1];
                gl.ReadPixels(2, 30, 1, 1, PixelFormat.Rgba, PixelType.UnsignedByte, pixel);
                if ((uint)*pixel != 0xff707070) throw new Exception($"Unexpected screen pixel {*pixel:x8}.");
            }
            if (gl.GetError() != 0) throw new Exception("Unexpected GL error.");
        }
        finally
        {
            EglNative.MakeCurrent(display, 0, 0, 0);
            if (context != 0) EglNative.DestroyContext(display, context);
            if (surface != 0) EglNative.DestroySurface(display, surface);
            EglNative.Terminate(display);
        }
    }
}
