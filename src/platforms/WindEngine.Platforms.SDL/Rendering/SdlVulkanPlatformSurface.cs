namespace WindEngine.Platforms.SDL
{
    using WindEngine;
    using Silk.NET.Core.Native;
    using Silk.NET.SDL;
    using System;
    using System.Collections.Generic;

    internal unsafe sealed class SdlVulkanPlatformSurface : IVulkanPlatformSurface
    {
        private readonly Sdl sdl;
        private readonly Window* window;
        private readonly string[] requiredExtensions;
        public SdlVulkanPlatformSurface(Sdl sdl, Window* window)
        {
            this.sdl = sdl ?? throw new ArgumentNullException(nameof(sdl));
            this.window = window != null ? window : throw new ArgumentException("A valid SDL window is required.", nameof(window));
            requiredExtensions = GetRequiredExtensions();
        }

        public IReadOnlyList<string> RequiredInstanceExtensions => requiredExtensions;
        public bool RequiresPersistentMappedMemoryFlush => false;
        public bool RequiresSurfaceTransformCompensation => false;

        public ulong CreateSurface(nint instance, Func<string, nint> getInstanceProcAddress)
        {
            VkNonDispatchableHandle surface = default;
            SdlBool result = sdl.VulkanCreateSurface(window, new VkHandle(instance), ref surface);
            if (result == SdlBool.False || surface.Handle == 0)
            {
                throw new InvalidOperationException("SDL Vulkan surface creation failed: " + SdlHost.GetSdlError(sdl));
            }

            return surface.Handle;
        }

        private string[] GetRequiredExtensions()
        {
            uint count = 0;
            if (sdl.VulkanGetInstanceExtensions(window, ref count, (byte**)null) == SdlBool.False || count == 0)
            {
                throw new InvalidOperationException("SDL could not query Vulkan instance extensions: " + SdlHost.GetSdlError(sdl));
            }

            byte** names = stackalloc byte*[checked((int)count)];
            if (sdl.VulkanGetInstanceExtensions(window, ref count, names) == SdlBool.False)
            {
                throw new InvalidOperationException("SDL could not enumerate Vulkan instance extensions: " + SdlHost.GetSdlError(sdl));
            }

            string[] extensions = new string[count];
            for (int i = 0; i < extensions.Length; i++)
            {
                extensions[i] = SilkMarshal.PtrToString((nint)names[i]) ?? throw new InvalidOperationException("SDL returned an invalid Vulkan instance extension name.");
            }

            return extensions;
        }
    }
}
