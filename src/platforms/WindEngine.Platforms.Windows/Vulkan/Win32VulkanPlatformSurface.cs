using WindEngine.Graphics.Vulkan;
namespace WindEngine.Platforms.Windows
{
    using WindEngine;
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;

    internal sealed unsafe class Win32VulkanPlatformSurface : IVulkanPlatformSurface
    {
        private const uint Win32SurfaceCreateInfoKhr = 1000009000;
        private static readonly string[] requiredExtensions = ["VK_KHR_surface", "VK_KHR_win32_surface"];
        private readonly nint windowHandle;
        public Win32VulkanPlatformSurface(nint windowHandle)
        {
            this.windowHandle = windowHandle;
        }

        public IReadOnlyList<string> RequiredInstanceExtensions => requiredExtensions;
        public bool RequiresPersistentMappedMemoryFlush => false;
        public bool RequiresSurfaceTransformCompensation => false;

        public ulong CreateSurface(nint instance, Func<string, nint> getInstanceProcAddress)
        {
            nint address = getInstanceProcAddress("vkCreateWin32SurfaceKHR");
            if (address == 0)
            {
                throw new EntryPointNotFoundException("vkCreateWin32SurfaceKHR");
            }

            Win32SurfaceCreateInfo createInfo = new()
            {
                SType = Win32SurfaceCreateInfoKhr,
                HInstance = GetModuleHandleW(null),
                Hwnd = this.windowHandle
            };
            ulong surface = 0;
            int result = ((delegate* unmanaged<nint, Win32SurfaceCreateInfo*, void*, ulong*, int>)address)(instance, &createInfo, null, &surface);
            if (result != 0)
            {
                throw new InvalidOperationException($"vkCreateWin32SurfaceKHR failed with Vulkan result {result}.");
            }

            return surface;
        }

        [DllImport("kernel32.dll", CallingConvention = CallingConvention.Winapi)]
        private static extern nint GetModuleHandleW(char* moduleName);
        [StructLayout(LayoutKind.Sequential)]
        private struct Win32SurfaceCreateInfo
        {
            public uint SType;
            public void* PNext;
            public uint Flags;
            public nint HInstance;
            public nint Hwnd;
        }
    }
}
