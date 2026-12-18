using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics;

// Shared DXGI 1.4 extension. Older Windows versions may not expose IDXGIAdapter3.
internal static unsafe class DxgiMemory
{
    private static readonly Guid Adapter3 = new("645967a4-1392-4310-a798-8053ce3e93fd");

    internal static void* Open(void* adapter)
    {
        Guid id = Adapter3;
        void* result = null;
        int hr = ((delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)(*(void***)adapter)[0])(adapter, &id, &result);
        return hr >= 0 ? result : null;
    }

    // IDXGIAdapter::GetDesc is also available on systems without DXGI 1.4.
    internal static GraphicsBudgetEstimate Capacity(void* adapter)
    {
        if (adapter == null) return default;
        AdapterDesc desc = default;
        int hr = ((delegate* unmanaged[Stdcall]<void*, AdapterDesc*, int>)(*(void***)adapter)[8])(adapter, &desc);
        if (hr < 0) return default;
        long dedicated = (long)desc.DedicatedVideoMemory;
        long shared = (long)desc.SharedSystemMemory;
        // On integrated adapters, dedicated memory can be a tiny firmware reservation.
        return dedicated >= 128 * GraphicsBudgetEstimate.MiB || shared <= dedicated
            ? GraphicsBudgetEstimate.FromCapacity(dedicated)
            : GraphicsBudgetEstimate.FromSharedLimit(shared);
    }

    private struct AdapterDesc
    {
        internal fixed ushort Description[128];
        internal uint VendorId, DeviceId, SubSysId, Revision;
        internal nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        internal uint LuidLow, LuidHigh;
    }

    internal static GraphicsMemoryInfo Query(void* adapter3)
    {
        if (adapter3 == null) return default;
        // QueryVideoMemoryInfo, node 0, DXGI_MEMORY_SEGMENT_GROUP_LOCAL.
        VideoMemoryInfo info = default;
        int hr = ((delegate* unmanaged[Stdcall]<void*, uint, int, VideoMemoryInfo*, int>)(*(void***)adapter3)[14])(adapter3, 0, 0, &info);
        return hr >= 0 && info.Budget > 0 ? new(info.Budget, info.CurrentUsage) : default;
    }

    private struct VideoMemoryInfo
    {
        internal long Budget, CurrentUsage, AvailableForReservation, CurrentReservation;
    }
}
