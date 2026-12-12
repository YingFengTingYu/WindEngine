using System;
using System.Collections.Generic;

namespace WindEngine.Graphics.Vulkan
{
    public interface IVulkanPlatformSurface
    {
        IReadOnlyList<string> RequiredInstanceExtensions { get; }

        bool RequiresPersistentMappedMemoryFlush { get; }

        bool RequiresSurfaceTransformCompensation { get; }

        ulong CreateSurface(nint instance, Func<string, nint> getInstanceProcAddress);
    }
}
