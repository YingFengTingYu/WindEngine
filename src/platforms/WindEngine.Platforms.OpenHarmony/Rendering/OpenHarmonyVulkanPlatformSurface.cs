using WindEngine.Graphics.Vulkan;
using WindEngine;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.OpenHarmony
{
    internal sealed unsafe class OpenHarmonyVulkanPlatformSurface : IVulkanPlatformSurface
    {
        private const uint SurfaceCreateInfoOhos = 1000685000;
        private static readonly string[] RequiredExtensions = ["VK_KHR_surface", "VK_OHOS_surface"];
        private readonly nint nativeWindow;
        public OpenHarmonyVulkanPlatformSurface(nint nativeWindow)
        {
            this.nativeWindow = nativeWindow != 0 ? nativeWindow : throw new ArgumentException("A valid OHNativeWindow is required.", nameof(nativeWindow));
        }

        public IReadOnlyList<string> RequiredInstanceExtensions => RequiredExtensions;
        public bool RequiresPersistentMappedMemoryFlush => true;
        public bool RequiresSurfaceTransformCompensation => true;

        public ulong CreateSurface(nint instance, Func<string, nint> getInstanceProcAddress)
        {
            nint address = getInstanceProcAddress("vkCreateSurfaceOHOS");
            if (address == 0)
            {
                throw new EntryPointNotFoundException("vkCreateSurfaceOHOS");
            }

            OhosSurfaceCreateInfo createInfo = new()
            {
                SType = SurfaceCreateInfoOhos,
                Window = nativeWindow
            };
            ulong surface = 0;
            int result = ((delegate* unmanaged<nint, OhosSurfaceCreateInfo*, void*, ulong*, int>)address)(instance, &createInfo, null, &surface);
            if (result != 0)
            {
                throw new InvalidOperationException($"vkCreateSurfaceOHOS failed with Vulkan result {result}.");
            }

            return surface;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct OhosSurfaceCreateInfo
        {
            public uint SType;
            public void* PNext;
            public uint Flags;
            public nint Window;
        }
    }
}
