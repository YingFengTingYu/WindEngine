using System.Runtime.InteropServices;
using WindEngine.Graphics.Direct3D10.Bindings;
using WindEngine.Graphics.Direct3D10.Interop;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.Direct3D10;

public static unsafe class D3D10Support
{
    // Keep modules loaded while their COM vtables may still be in use. The two runtimes
    // have different signatures, SDK versions and capabilities. Never require d3d11.dll.
    private static readonly nint runtime1 = Load("d3d10_1.dll");
    private static readonly nint runtime = Load("d3d10.dll");

    private static nint Load(string name)
        => NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, name), out nint module) ? module : 0;

    public static bool TryProbe(out string unavailableReason)
    {
        unavailableReason = runtime1 == 0 && runtime == 0 ? "Neither d3d10_1.dll nor d3d10.dll is available." : null;
        return unavailableReason == null;
    }

    internal static void Create(SwapChainDesc* description, bool warp, out ComPtr<ID3D10Device> device,
        out ComPtr<IDXGISwapChain> swapChain, out D3DFeatureLevel level, out bool useDevice1)
    {
        if (!TryProbe(out string reason)) throw new DllNotFoundException(reason);
        bool originalOnly = Environment.GetEnvironmentVariable("WINDENGINE_D3D10_RUNTIME") switch
        {
            null or "" or "auto" => false,
            "10.0" => true,
            _ => throw new InvalidOperationException("WINDENGINE_D3D10_RUNTIME must be auto or 10.0.")
        };
        var type = warp ? D3DDriverType.Warp : D3DDriverType.Hardware;
        var levels = Direct3DLevels.Requested("D3D10", D3DFeatureLevel.Level91, D3DFeatureLevel.Level101);
        int last = unchecked((int)0x887A0004); // DXGI_ERROR_UNSUPPORTED
        foreach (var requested in levels)
        {
            if (!originalOnly && TryCreate(runtime1, true, requested, description, type, out device, out swapChain, ref last))
            {
                useDevice1 = true;
                level = device.GetFeatureLevel1();
                return;
            }
            if (requested == D3DFeatureLevel.Level100 &&
                TryCreate(runtime, false, requested, description, type, out device, out swapChain, ref last))
            {
                useDevice1 = false;
                level = requested;
                return;
            }
        }
        throw new COMException($"No D3D10 device in the requested range ({levels[0].Display()} to {levels[levels.Length - 1].Display()}).", last);
    }

    private static bool TryCreate(nint module, bool version1, D3DFeatureLevel level, SwapChainDesc* desc,
        D3DDriverType type, out ComPtr<ID3D10Device> device, out ComPtr<IDXGISwapChain> chain, ref int hr)
    {
        device = default;
        chain = default;
        string entry = desc == null ? "D3D10CreateDevice" : "D3D10CreateDeviceAndSwapChain";
        if (module == 0 || !NativeLibrary.TryGetExport(module, version1 ? entry + "1" : entry, out nint fn)) return false;

        const uint sdk = 29, sdk1 = 32, bgra = 0x20;
        uint flags = version1 ? bgra : 0;
        while (true)
        {
            ID3D10Device* native = null;
            IDXGISwapChain* swap = null;
            if (version1)
            {
                hr = desc == null
                    ? ((delegate* unmanaged[Stdcall]<void*, D3DDriverType, void*, uint, uint, uint, ID3D10Device**, int>)fn)
                        (null, type, null, flags, (uint)level, sdk1, &native)
                    : ((delegate* unmanaged[Stdcall]<void*, D3DDriverType, void*, uint, uint, uint, SwapChainDesc*, IDXGISwapChain**, ID3D10Device**, int>)fn)
                        (null, type, null, flags, (uint)level, sdk1, desc, &swap, &native);
            }
            else
            {
                hr = desc == null
                    ? ((delegate* unmanaged[Stdcall]<void*, D3DDriverType, void*, uint, uint, ID3D10Device**, int>)fn)
                        (null, type, null, 0, sdk, &native)
                    : ((delegate* unmanaged[Stdcall]<void*, D3DDriverType, void*, uint, uint, SwapChainDesc*, IDXGISwapChain**, ID3D10Device**, int>)fn)
                        (null, type, null, 0, sdk, desc, &swap, &native);
            }
            if (hr >= 0)
            {
                device.Handle = native;
                chain.Handle = swap;
                return true;
            }
            ComInterop.Release(swap);
            ComInterop.Release(native);
            // Some older 10.1 runtimes/drivers reject optional BGRA support.
            // Retry the same level without that flag before lowering the feature level.
            if (flags == 0 || (hr != unchecked((int)0x80070057) && hr != unchecked((int)0x887A0004))) return false;
            flags = 0;
        }
    }

    private static readonly Guid dxgiDeviceId = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    internal static GraphicsMemoryInfo QueryMemory(ID3D10Device* device, out GraphicsBudgetEstimate capacity)
    {
        capacity = default;
        if (device == null) return default;
        void* dxgiDevice = null;
        void* adapter = null;
        void* adapter3 = null;
        try
        {
            Guid id = dxgiDeviceId;
            if (((delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)(*(void***)device)[0])(device, &id, &dxgiDevice) < 0 ||
                ((delegate* unmanaged[Stdcall]<void*, void**, int>)(*(void***)dxgiDevice)[7])(dxgiDevice, &adapter) < 0)
                return default;
            adapter3 = DxgiMemory.Open(adapter);
            var info = DxgiMemory.Query(adapter3);
            if (info.BudgetBytes <= 0) capacity = DxgiMemory.Capacity(adapter);
            return info;
        }
        finally
        {
            ComInterop.Release(adapter3);
            ComInterop.Release(adapter);
            ComInterop.Release(dxgiDevice);
        }
    }
}
