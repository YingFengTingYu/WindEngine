using System.Runtime.InteropServices;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Vulkan;
using WindEngine.Platforms.Linux;

// No loader or display required. Simulate losing a required symbol after creating an instance.
internal sealed unsafe class VulkanStartupSmoke : IVulkanPlatformSurface
{
    private static int destroyed;
    public IReadOnlyList<string> RequiredInstanceExtensions => [];
    public bool RequiresPersistentMappedMemoryFlush => false;
    public bool RequiresSurfaceTransformCompensation => false;
    public ulong CreateSurface(nint instance, Func<string, nint> getInstanceProcAddress) =>
        throw new Exception("A partially loaded instance must not create a surface.");

    internal static void Run(LinuxHost host)
    {
        destroyed = 0;
        int attempts = 0;
        LinuxGraphicsSelection.Create(GraphicsBackend.Auto, "Vulkan", backend =>
        {
            attempts++;
            if (backend == GraphicsBackend.Vulkan)
            {
                using var driver = new VulkanGraphicsDriver(host, new VulkanStartupSmoke(), Resolve);
                throw new Exception("An incomplete Vulkan loader was accepted.");
            }
            if (destroyed != 1) throw new Exception("Vulkan instance was not released before fallback.");
            return backend;
        }, out var selected);
        if (selected != GraphicsBackend.OpenGL || attempts != 2 || destroyed != 1)
            throw new Exception("Unexpected Vulkan fallback sequence.");
    }

    private static nint Resolve(nint instance, string name) => name switch
    {
        "vkEnumerateInstanceExtensionProperties" => (nint)(delegate* unmanaged<byte*, uint*, void*, int>)&Enumerate,
        "vkCreateInstance" => (nint)(delegate* unmanaged<void*, void*, nint*, int>)&Create,
        "vkDestroyInstance" => (nint)(delegate* unmanaged<nint, void*, void>)&Destroy,
        _ => 0
    };

    [UnmanagedCallersOnly]
    private static int Enumerate(byte* layer, uint* count, void* properties)
    {
        *count = 0;
        return 0;
    }

    [UnmanagedCallersOnly]
    private static int Create(void* info, void* allocator, nint* instance)
    {
        *instance = 42;
        return 0;
    }

    [UnmanagedCallersOnly]
    private static void Destroy(nint instance, void* allocator)
    {
        if (instance == 42) destroyed++;
    }
}
