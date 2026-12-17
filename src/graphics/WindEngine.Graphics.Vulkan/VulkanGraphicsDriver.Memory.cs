using System.Runtime.InteropServices;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.Vulkan;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkPhysicalDeviceMemoryProperties2
{
    internal VkStructureType SType;
    internal void* PNext;
    internal VkPhysicalDeviceMemoryProperties Properties;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct VkPhysicalDeviceMemoryBudgetPropertiesEXT
{
    internal VkStructureType SType;
    internal void* PNext;
    internal fixed ulong HeapBudget[16];
    internal fixed ulong HeapUsage[16];
}

public unsafe sealed partial class VulkanGraphicsDriver : IGraphicsMemorySource, IGraphicsBudgetSource
{
    private PfnVkGetPhysicalDeviceMemoryProperties2KHR queryMemory;

    GraphicsMemoryInfo IGraphicsMemorySource.QueryMemory()
    {
        if (disposed || queryMemory == null) return default;
        VkPhysicalDeviceMemoryBudgetPropertiesEXT budget = new() { SType = (VkStructureType)1000237000 };
        VkPhysicalDeviceMemoryProperties2 properties = new() { SType = (VkStructureType)1000059006, PNext = &budget };
        queryMemory(physicalDevice, &properties);
        // A heap can have several memory types. Count device-local heaps only once, including on UMA.
        long total = 0, used = 0;
        var heaps = (MemoryHeap*)properties.Properties.MemoryHeaps;
        for (int i = 0; i < properties.Properties.MemoryHeapCount; i++)
        {
            if ((heaps[i].Flags & 1) == 0) continue;
            total += (long)budget.HeapBudget[i];
            used += (long)budget.HeapUsage[i];
        }
        return total > 0 ? new(total, used) : default;
    }

    GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
    {
        if (disposed) return default;
        var platform = GraphicsBudgetEstimate.FromHost(host, trackedBytes);
        // Vulkan 1.0 always exposes heap capacity, even without VK_EXT_memory_budget.
        // Separate heaps need not be interchangeable. Use the largest local heap.
        ulong largest = 0;
        fixed (VkPhysicalDeviceMemoryProperties* properties = &memoryProperties)
        {
            var heaps = (MemoryHeap*)properties->MemoryHeaps;
            for (int i = 0; i < properties->MemoryHeapCount; i++)
                if ((heaps[i].Flags & 1) != 0) largest = Math.Max(largest, heaps[i].Size);
        }
        var device = GraphicsBudgetEstimate.FromCapacity((long)largest);
        return device.Bytes <= 0 || platform.Bytes > 0 && platform.Bytes < device.Bytes ? platform : device;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryHeap
    {
        internal ulong Size;
        internal uint Flags;
    }
}
