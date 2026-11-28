using System;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.OpenHarmony
{
    internal static class OpenHarmonyVulkanSupport
    {
        private const string VulkanLoaderName = "libvulkan.so";
        public static bool TryProbe(out string unavailableReason)
        {
            if (!NativeLibrary.TryLoad(VulkanLoaderName, out nint loaderHandle))
            {
                unavailableReason = $"{VulkanLoaderName} could not be loaded";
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

        public static nint Load()
        {
            return NativeLibrary.Load(VulkanLoaderName);
        }
    }
}
