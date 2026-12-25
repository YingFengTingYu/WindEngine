using WindEngine.App;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Vulkan;
using System.Runtime.InteropServices;
using WindEngine.Graphics.OpenGL.Bindings;

namespace WindEngine.Platforms.FreeBSD;

internal abstract class WaylandGraphicsSession : IDisposable
{
    internal abstract IGraphicsDriver Driver { get; }
    internal virtual Func<PresentMode, PresentationSupport> Configure => null;
    internal abstract void Resize(int width, int height);
    internal abstract void Present(bool drewFrame);
    public abstract void Dispose();

    internal static WaylandGraphicsSession Create(FreeBSDHost host, WaylandWindow window, FreeBSDWindowOptions options)
        => options.Backend == GraphicsBackend.Vulkan ? new VulkanSession(host, window)
            : new GlSession(host, window, options.Backend == GraphicsBackend.OpenGL, options.AllowGles2Fallback);

    private sealed class GlSession : WaylandGraphicsSession
    {
        private readonly WaylandEglWindow egl;
        internal override Func<PresentMode, PresentationSupport> Configure => egl.Configure;
        private OpenGLApi api;
        private OpenGLGraphicsDriver driver;

        internal GlSession(FreeBSDHost host, WaylandWindow window, bool desktop, bool allowEs2)
        {
            egl = new WaylandEglWindow(window, desktop, allowEs2, host.VerticalSync);
            try
            {
                api = OpenGLApi.GetApi(egl.GetProcAddress);
                driver = desktop ? new OpenGLGraphicsDriver(host, api) : new OpenGLESGraphicsDriver(host, api);
            }
            catch (Exception error) { throw DisposalBatch.Preserve(error, Dispose); }
        }

        internal override IGraphicsDriver Driver => driver;
        internal override void Resize(int width, int height)
        {
            if (egl.Resize(width, height)) driver.OnDrawableSizeChanged();
        }
        internal override void Present(bool drewFrame)
        {
            if (drewFrame) driver.Present();
            else
            {
                // An inactive surface still needs its first initialized buffer in order to map.
                api.ClearColor(0, 0, 0, 1);
                api.Clear(ClearBufferMask.ColorBufferBit);
            }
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

    private sealed class VulkanSession : WaylandGraphicsSession
    {
        private nint loader;
        private readonly VulkanGraphicsDriver driver;
        internal VulkanSession(FreeBSDHost host, WaylandWindow window)
        {
            loader = FreeBSDInterop.Load("libvulkan.so.1");
            try { driver = new VulkanGraphicsDriver(host, loader, new VulkanSurface(window.Display, window.Surface)); }
            catch { FreeBSDInterop.Free(loader); throw; }
        }

        internal override IGraphicsDriver Driver => driver;
        internal override void Resize(int width, int height) => driver.OnClientSizeChanged();
        internal override void Present(bool drewFrame) => driver.Present(); // The driver initializes unused swapchain images.
        public override void Dispose()
        {
            nint library = loader;
            if (library == 0) return;
            loader = 0;
            try { driver.Dispose(); }
            finally { FreeBSDInterop.Free(library); }
        }
    }

    private sealed unsafe class VulkanSurface(nint display, nint surface) : IVulkanPlatformSurface
    {
        private static readonly IReadOnlyList<string> Extensions = ["VK_KHR_surface", "VK_KHR_wayland_surface"];
        public IReadOnlyList<string> RequiredInstanceExtensions => Extensions;
        public bool RequiresPersistentMappedMemoryFlush => false;
        public bool RequiresSurfaceTransformCompensation => false;

        public ulong CreateSurface(nint instance, Func<string, nint> getInstanceProcAddress)
        {
            nint proc = getInstanceProcAddress("vkCreateWaylandSurfaceKHR");
            if (proc == 0) throw new PlatformNotSupportedException("Vulkan does not expose VK_KHR_wayland_surface.");
            CreateInfo info = new() { Type = 1000006000, Display = display, Surface = surface };
            var create = Marshal.GetDelegateForFunctionPointer<CreateSurfaceProc>(proc);
            ulong nativeHandle = 0;
            int result = create(instance, &info, 0, &nativeHandle);
            if (result != 0 || nativeHandle == 0)
                throw new GraphicsDeviceException($"vkCreateWaylandSurfaceKHR failed (VkResult {result}).");
            return nativeHandle;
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
            public nint Surface;
        }
    }
}
