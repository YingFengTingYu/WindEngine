using global::Android.Content.PM;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Android
{
    internal static class AndroidVulkanSupport
    {
        private const string VulkanLoaderName = "libvulkan.so";
        private const int VulkanApiVersion10 = 0x00400000;
        public static bool TryProbe(out string unavailableReason)
        {
            PackageManager packageManager = Application.Context.PackageManager;
            if (!packageManager.HasSystemFeature(PackageManager.FeatureVulkanHardwareLevel, 0))
            {
                unavailableReason = "Android does not report Vulkan hardware support";
                return false;
            }

            if (!packageManager.HasSystemFeature(PackageManager.FeatureVulkanHardwareVersion, VulkanApiVersion10))
            {
                unavailableReason = "Android does not report Vulkan 1.0 support";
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
