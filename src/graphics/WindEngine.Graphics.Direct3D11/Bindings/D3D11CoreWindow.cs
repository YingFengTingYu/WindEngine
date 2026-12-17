using WindEngine.Graphics.Direct3D11.Interop;
using WindEngine.Graphics.Rendering;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Direct3D11.Bindings
{
    internal static unsafe partial class D3D11CoreWindow
    {
        private static readonly Guid dxgiDeviceId = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        private static readonly Guid dxgiFactory2Id = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
        [LibraryImport("d3d11.dll", EntryPoint = "D3D11CreateDevice")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
        internal static partial int CreateDevice(void* adapter, D3DDriverType driverType, void* software, uint flags, D3DFeatureLevel* featureLevels, uint featureLevelCount, uint sdkVersion, ID3D11Device** device, D3DFeatureLevel* selectedFeatureLevel, ID3D11DeviceContext** context);
        internal static GraphicsMemoryInfo QueryMemory(ID3D11Device* device, out GraphicsBudgetEstimate capacity)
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

        internal static IDXGISwapChain* CreateSwapChain(ID3D11Device* device, nint coreWindow, int width, int height)
        {
            void* dxgiDevice = null;
            void* adapter = null;
            void* factory = null;
            IDXGISwapChain* swapChain = null;
            try
            {
                Guid deviceId = dxgiDeviceId;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)(*(void***)device)[0])(device, &deviceId, &dxgiDevice));
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<void*, void**, int>)(*(void***)dxgiDevice)[7])(dxgiDevice, &adapter));
                Guid factoryId = dxgiFactory2Id;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)(*(void***)adapter)[6])(adapter, &factoryId, &factory));
                SwapChainDesc1 description = new()
                {
                    Width = (uint)Math.Max(1, width),
                    Height = (uint)Math.Max(1, height),
                    Format = Format.FormatB8G8R8A8Unorm,
                    Sample = new SampleDesc(1, 0),
                    Usage = 0x20,
                    BufferCount = 2,
                    SwapEffect = SwapEffect.FlipSequential
                };
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<void*, ID3D11Device*, nint, SwapChainDesc1*, void*, IDXGISwapChain**, int>)(*(void***)factory)[16])(factory, device, coreWindow, &description, null, &swapChain));
                return swapChain;
            }
            finally
            {
                ComInterop.Release(factory);
                ComInterop.Release(adapter);
                ComInterop.Release(dxgiDevice);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SwapChainDesc1
        {
            public uint Width;
            public uint Height;
            public Format Format;
            public Bool32 Stereo;
            public SampleDesc Sample;
            public uint Usage;
            public uint BufferCount;
            public uint Scaling;
            public SwapEffect SwapEffect;
            public uint AlphaMode;
            public uint Flags;
        }
    }
}
