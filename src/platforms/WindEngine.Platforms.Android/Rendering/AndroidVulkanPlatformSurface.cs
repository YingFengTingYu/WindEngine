using WindEngine.Graphics.Vulkan;
using WindEngine;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Android
{
    internal sealed unsafe class AndroidVulkanPlatformSurface : IVulkanPlatformSurface
    {
        private const uint AndroidSurfaceCreateInfoKhr = 1000008000;
        private static readonly string[] RequiredExtensions = ["VK_KHR_surface", "VK_KHR_android_surface"];
        private readonly nint nativeWindow;
        public AndroidVulkanPlatformSurface(nint nativeWindow)
        {
            this.nativeWindow = nativeWindow != 0 ? nativeWindow : throw new ArgumentException("A valid ANativeWindow is required.", nameof(nativeWindow));
        }

        public IReadOnlyList<string> RequiredInstanceExtensions => RequiredExtensions;
        public bool RequiresPersistentMappedMemoryFlush => false;
        public bool RequiresSurfaceTransformCompensation => true;

        public ulong CreateSurface(nint instance, Func<string, nint> getInstanceProcAddress)
        {
            nint address = getInstanceProcAddress("vkCreateAndroidSurfaceKHR");
            if (address == 0)
            {
                throw new EntryPointNotFoundException("vkCreateAndroidSurfaceKHR");
            }

            AndroidSurfaceCreateInfo createInfo = new()
            {
                SType = AndroidSurfaceCreateInfoKhr,
                Window = nativeWindow
            };
            ulong surface = 0;
            int result = ((delegate* unmanaged<nint, AndroidSurfaceCreateInfo*, void*, ulong*, int>)address)(instance, &createInfo, null, &surface);
            if (result != 0)
            {
                throw new InvalidOperationException($"vkCreateAndroidSurfaceKHR failed with Vulkan result {result}.");
            }

            return surface;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AndroidSurfaceCreateInfo
        {
            public uint SType;
            public void* PNext;
            public uint Flags;
            public nint Window;
        }
    }
}
