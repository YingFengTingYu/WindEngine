using WindEngine.Graphics.Vulkan;
namespace WindEngine.Platforms.SDL
{
    using WindEngine;
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;

    internal unsafe sealed class SdlVulkanPlatformSurface : IVulkanPlatformSurface
    {
        private readonly SdlWindow* window;
        private readonly string[] requiredExtensions;
        public SdlVulkanPlatformSurface(SdlWindow* window)
        {
            this.window = window != null ? window : throw new ArgumentException("A valid SDL window is required.", nameof(window));
            requiredExtensions = GetRequiredExtensions();
        }

        public IReadOnlyList<string> RequiredInstanceExtensions => requiredExtensions;
        public bool RequiresPersistentMappedMemoryFlush => false;
        public bool RequiresSurfaceTransformCompensation => false;

        public ulong CreateSurface(nint instance, Func<string, nint> getInstanceProcAddress)
        {
            SdlBool result = SdlNative.VulkanCreateSurface(window, instance, out ulong surface);
            if (result == SdlBool.False || surface == 0)
            {
                throw new InvalidOperationException("SDL Vulkan surface creation failed: " + SdlNative.GetErrorMessage());
            }

            return surface;
        }

        private string[] GetRequiredExtensions()
        {
            uint count = 0;
            if (SdlNative.VulkanGetInstanceExtensions(window, ref count, (byte**)null) == SdlBool.False || count == 0)
            {
                throw new InvalidOperationException("SDL could not query Vulkan instance extensions: " + SdlNative.GetErrorMessage());
            }

            byte** names = stackalloc byte*[checked((int)count)];
            if (SdlNative.VulkanGetInstanceExtensions(window, ref count, names) == SdlBool.False)
            {
                throw new InvalidOperationException("SDL could not enumerate Vulkan instance extensions: " + SdlNative.GetErrorMessage());
            }

            string[] extensions = new string[count];
            for (int i = 0; i < extensions.Length; i++)
            {
                extensions[i] = Marshal.PtrToStringUTF8((nint)names[i]) ?? throw new InvalidOperationException("SDL returned an invalid Vulkan instance extension name.");
            }

            return extensions;
        }
    }
}
