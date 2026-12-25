using WindEngine.App;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Vulkan;
using System.Runtime.InteropServices;
using WindEngine.Graphics.OpenGL.Bindings;

namespace WindEngine.Platforms.NetBSD;

internal abstract class X11GraphicsSession : IDisposable
{
    internal abstract IGraphicsDriver Driver { get; }
    internal virtual Func<PresentMode, PresentationSupport> Configure => null;
    internal abstract (int Width, int Height) Size(int width, int height);
    internal abstract void SizeChanged();
    internal abstract void Present();
    public abstract void Dispose();

    internal static X11GraphicsSession Create(NetBSDHost host, GraphicsBackend backend, nint display,
        nuint window, nuint visual, bool allowGles2Fallback) =>
        backend switch
        {
            GraphicsBackend.Vulkan => new VulkanSession(host, display, window),
            GraphicsBackend.OpenGL => DesktopGl(host, display, window, visual),
            _ => new GlSession(host, false, display, window, visual, allowGles2Fallback)
        };

    private static X11GraphicsSession DesktopGl(NetBSDHost host, nint display, nuint window, nuint visual)
    {
        try { return new GlxSession(host, display, window, visual); }
        catch (Exception error) when (GraphicsBackendSelection.IsUnavailable(error))
        { return new GlSession(host, true, display, window, visual, false); }
    }

    private sealed class GlxSession : X11GraphicsSession
    {
        private readonly GlxWindow context;
        internal override Func<PresentMode, PresentationSupport> Configure => context.Configure;
        private OpenGLApi api;
        private OpenGLGraphicsDriver driver;

        internal GlxSession(NetBSDHost host, nint display, nuint window, nuint visual)
        {
            context = new GlxWindow(display, window, visual, host.VerticalSync);
            try
            {
                api = OpenGLApi.GetApi(context.GetProcAddress);
                driver = new OpenGLGraphicsDriver(host, api);
            }
            catch (Exception error) { throw DisposalBatch.Preserve(error, Dispose); }
        }

        internal override IGraphicsDriver Driver => driver;
        internal override (int, int) Size(int width, int height) => (width, height);
        internal override void SizeChanged() => driver.OnDrawableSizeChanged();
        internal override void Present() { driver.Present(); context.Swap(); }

        public override void Dispose()
        {
            var cleanup = new DisposalBatch();
            cleanup.Dispose(driver);
            cleanup.Dispose(api);
            cleanup.Dispose(context);
            cleanup.ThrowIfFailed();
        }
    }

    private sealed class GlSession : X11GraphicsSession
    {
        private readonly EglWindow egl;
        internal override Func<PresentMode, PresentationSupport> Configure => egl.Configure;
        private OpenGLApi api;
        private OpenGLGraphicsDriver driver;

        internal GlSession(NetBSDHost host, bool desktop, nint display, nuint window, nuint visual, bool allowGles2)
        {
            egl = new EglWindow(display, window, visual, desktop, allowGles2, host.VerticalSync);
            try
            {
                api = OpenGLApi.GetApi(egl.GetProcAddress);
                driver = desktop ? new OpenGLGraphicsDriver(host, api) : new OpenGLESGraphicsDriver(host, api);
            }
            catch (Exception error) { throw DisposalBatch.Preserve(error, Dispose); }
        }

        internal override IGraphicsDriver Driver => driver;
        internal override (int, int) Size(int width, int height) => egl.Size(width, height);
        internal override void SizeChanged() => driver.OnDrawableSizeChanged();

        internal override void Present()
        {
            driver.Present();
            egl.Swap();
        }

        public override void Dispose()
        {
            var cleanup = new DisposalBatch();
            cleanup.Dispose(driver);
            cleanup.Dispose(api);
            cleanup.Dispose(egl);
            driver = null;
            api = null;
            cleanup.ThrowIfFailed();
        }
    }

    private sealed class VulkanSession(NetBSDHost host, nint display, nuint window) : X11GraphicsSession
    {
        private readonly VulkanGraphicsDriver driver = new(host, new XlibVulkanSurface(display, window), GetInstanceProcAddress);

        internal override IGraphicsDriver Driver => driver;
        internal override (int, int) Size(int width, int height) => (width, height);
        internal override void SizeChanged() => driver.OnClientSizeChanged();
        internal override void Present() => driver.Present();
        public override void Dispose() => driver.Dispose();

        private static nint GetInstanceProcAddress(nint instance, string name)
        {
            try { return VulkanSystem(instance, name); }
            catch (DllNotFoundException) { return VulkanPkgsrc(instance, name); }
        }

        [DllImport("libvulkan.so.1", EntryPoint = "vkGetInstanceProcAddr", CallingConvention = CallingConvention.Cdecl)]
        private static extern nint VulkanSystem(nint instance, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        [DllImport("/usr/pkg/lib/libvulkan.so.1", EntryPoint = "vkGetInstanceProcAddr", CallingConvention = CallingConvention.Cdecl)]
        private static extern nint VulkanPkgsrc(nint instance, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    }

    private sealed unsafe class XlibVulkanSurface(nint display, nuint window) : IVulkanPlatformSurface
    {
        private static readonly IReadOnlyList<string> Extensions = ["VK_KHR_surface", "VK_KHR_xlib_surface"];
        public IReadOnlyList<string> RequiredInstanceExtensions => Extensions;
        public bool RequiresPersistentMappedMemoryFlush => false;
        public bool RequiresSurfaceTransformCompensation => false;

        public ulong CreateSurface(nint instance, Func<string, nint> getInstanceProcAddress)
        {
            nint address = getInstanceProcAddress("vkCreateXlibSurfaceKHR");
            if (address == 0) throw new PlatformNotSupportedException("Vulkan does not expose VK_KHR_xlib_surface.");
            // Native Window is an unsigned long; opaque VkSurfaceKHR uses a 64-bit slot.
            CreateInfo info = new() { Type = 1000004000, Display = display, Window = window };
            ulong result = 0;
            var create = Marshal.GetDelegateForFunctionPointer<CreateSurfaceProc>(address);
            int status = create(instance, &info, 0, &result);
            if (status != 0 || result == 0)
                throw new GraphicsDeviceException($"vkCreateXlibSurfaceKHR failed (VkResult {status}).");
            return result;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int CreateSurfaceProc(nint instance, CreateInfo* info, nint allocator, ulong* surface);

        [StructLayout(LayoutKind.Sequential)]
        private struct CreateInfo
        {
            public uint Type;
            public nint Next;
            public uint Flags;
            public nint Display;
            public nuint Window;
        }
    }
}
