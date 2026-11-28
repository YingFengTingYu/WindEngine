namespace WindEngine.Platforms.Windows
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;

    internal static class VulkanSupport
    {
        private const string VulkanLoaderName = "vulkan-1.dll";
        public static bool TryProbe(out string unavailableReason)
        {
            if (!File.Exists(Path.Combine(Environment.SystemDirectory, VulkanLoaderName)))
            {
                unavailableReason = "vulkan-1.dll was not found; install a Vulkan-capable graphics driver";
                return false;
            }

            unavailableReason = null;
            return true;
        }

        public static nint Load()
        {
            return NativeLibrary.Load(VulkanLoaderName);
        }
    }
}
