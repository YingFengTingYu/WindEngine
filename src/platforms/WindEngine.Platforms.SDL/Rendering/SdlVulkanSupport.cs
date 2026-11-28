namespace WindEngine.Platforms.SDL
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;

    internal static class SdlVulkanSupport
    {
        public static bool TryProbe(out string unavailableReason)
        {
            if (!TryResolveLibrary(out string libraryName, out unavailableReason))
            {
                return false;
            }

            if (!NativeLibrary.TryLoad(libraryName, out nint loaderHandle))
            {
                unavailableReason = $"{libraryName} could not be loaded";
                return false;
            }

            try
            {
                if (!NativeLibrary.TryGetExport(loaderHandle, "vkGetInstanceProcAddr", out _))
                {
                    unavailableReason = "vkGetInstanceProcAddr is unavailable";
                    return false;
                }

                unavailableReason = null;
                return true;
            }
            finally
            {
                NativeLibrary.Free(loaderHandle);
            }
        }

        public static nint Load(out string libraryName)
        {
            if (!TryResolveLibrary(out libraryName, out string unavailableReason))
            {
                throw new DllNotFoundException(unavailableReason);
            }

            return NativeLibrary.Load(libraryName);
        }

        private static bool TryResolveLibrary(out string libraryName, out string unavailableReason)
        {
            string configuredLibrary = Environment.GetEnvironmentVariable("WINDENGINE_VULKAN_LIBRARY");
            if (!string.IsNullOrWhiteSpace(configuredLibrary))
            {
                if (File.Exists(configuredLibrary) || CanLoad(configuredLibrary))
                {
                    libraryName = configuredLibrary;
                    unavailableReason = null;
                    return true;
                }

                libraryName = null;
                unavailableReason = $"WINDENGINE_VULKAN_LIBRARY points to an unavailable library: {configuredLibrary}";
                return false;
            }

            string[] candidates = OperatingSystem.IsWindows() ? ["vulkan-1.dll"] : ["libvulkan.so.1", "libvulkan.so"];
            foreach (string candidate in candidates)
            {
                if (CanLoad(candidate))
                {
                    libraryName = candidate;
                    unavailableReason = null;
                    return true;
                }
            }

            libraryName = null;
            unavailableReason = $"No Vulkan loader was found ({string.Join(", ", candidates)})";
            return false;
        }

        private static bool CanLoad(string libraryName)
        {
            if (!NativeLibrary.TryLoad(libraryName, out nint handle))
            {
                return false;
            }

            NativeLibrary.Free(handle);
            return true;
        }
    }
}
