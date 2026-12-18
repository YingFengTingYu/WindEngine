using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Direct3D12.Interop;
using System;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Direct3D12.Bindings
{
    internal static unsafe class D3D12NativeLibrary
    {
        private const string LibraryName = "d3d12.dll";
        private static readonly object syncRoot = new();
        private static IntPtr library;
        private static IntPtr createDevice;
        private static IntPtr serializeRootSignature;
        private static volatile bool loadAttempted;
        private static string loadError;
        public static bool TryLoad(out string error)
        {
            if (!loadAttempted)
            {
                lock (syncRoot)
                {
                    if (!loadAttempted)
                    {
                        Load();
                    }
                }
            }

            error = loadError;
            return library != IntPtr.Zero;
        }

        public static delegate* unmanaged[Stdcall]<void*, D3DFeatureLevel, Guid*, void**, int> GetCreateDevice()
        {
            EnsureLoaded();
            return (delegate* unmanaged[Stdcall]<void*, D3DFeatureLevel, Guid*, void**, int>)createDevice;
        }

        public static delegate* unmanaged[Stdcall]<RootSignatureDesc*, D3DRootSignatureVersion, ID3D10Blob**, ID3D10Blob**, int> GetSerializeRootSignature()
        {
            EnsureLoaded();
            return (delegate* unmanaged[Stdcall]<RootSignatureDesc*, D3DRootSignatureVersion, ID3D10Blob**, ID3D10Blob**, int>)serializeRootSignature;
        }

        private static void EnsureLoaded()
        {
            if (!TryLoad(out string error))
            {
                throw new DllNotFoundException(error);
            }
        }

        internal static bool TryLoadSystemLibrary(string name, out IntPtr handle)
        {
            return NativeLibrary.TryLoad(name, out handle) || NativeLibrary.TryLoad(name, typeof(D3D12NativeLibrary).Assembly, DllImportSearchPath.System32, out handle);
        }

        private static void Load()
        {
            if (!TryLoadSystemLibrary(LibraryName, out IntPtr loadedLibrary))
            {
                loadError = $"{LibraryName} is not available";
                loadAttempted = true;
                return;
            }

            if (!NativeLibrary.TryGetExport(loadedLibrary, "D3D12CreateDevice", out IntPtr loadedCreateDevice) || !NativeLibrary.TryGetExport(loadedLibrary, "D3D12SerializeRootSignature", out IntPtr loadedSerializeRootSignature))
            {
                NativeLibrary.Free(loadedLibrary);
                loadError = $"{LibraryName} does not expose the required D3D12 entry points";
                loadAttempted = true;
                return;
            }

            library = loadedLibrary;
            createDevice = loadedCreateDevice;
            serializeRootSignature = loadedSerializeRootSignature;
            // The exports are cached for the process lifetime; unloading here would invalidate them.
            loadAttempted = true;
        }
    }

    internal static unsafe class DxgiNativeLibrary
    {
        private const string LibraryName = "dxgi.dll";
        private static readonly object syncRoot = new();
        private static IntPtr library;
        private static IntPtr createFactory2;
        public static delegate* unmanaged[Stdcall]<uint, Guid*, void**, int> GetCreateFactory2()
        {
            if (createFactory2 == IntPtr.Zero)
            {
                lock (syncRoot)
                {
                    if (createFactory2 == IntPtr.Zero)
                    {
                        if (!D3D12NativeLibrary.TryLoadSystemLibrary(LibraryName, out IntPtr loadedLibrary) || !NativeLibrary.TryGetExport(loadedLibrary, "CreateDXGIFactory2", out IntPtr loadedCreateFactory2))
                        {
                            if (loadedLibrary != IntPtr.Zero)
                            {
                                NativeLibrary.Free(loadedLibrary);
                            }

                            throw new DllNotFoundException($"{LibraryName} or CreateDXGIFactory2 is unavailable.");
                        }

                        library = loadedLibrary;
                        createFactory2 = loadedCreateFactory2;
                    }
                }
            }

            return (delegate* unmanaged[Stdcall]<uint, Guid*, void**, int>)createFactory2;
        }
    }

    internal unsafe sealed class D3D12Api
    {
        private static readonly D3D12Api instance = new();
        private D3D12Api()
        {
        }

        public static D3D12Api GetApi()
        {
            D3D12NativeLibrary.TryLoad(out string error);
            if (error != null)
            {
                throw new DllNotFoundException(error);
            }

            return instance;
        }

        public int CreateDevice<TAdapter, TDevice>(ComPtr<TAdapter> adapter, D3DFeatureLevel minimumFeatureLevel, out ComPtr<TDevice> device)
            where TAdapter : unmanaged where TDevice : unmanaged
        {
            Guid deviceId = NativeGuids.Get<TDevice>();
            TDevice* nativeDevice = null;
            int hresult = D3D12NativeLibrary.GetCreateDevice()(adapter.Handle, minimumFeatureLevel, &deviceId, (void**)&nativeDevice);
            device = default;
            device.Handle = nativeDevice;
            return hresult;
        }

        public int CreateDevice(IUnknown* adapter, D3DFeatureLevel minimumFeatureLevel, Guid* interfaceId, void** device)
        {
            return D3D12NativeLibrary.GetCreateDevice()(adapter, minimumFeatureLevel, interfaceId, device);
        }

        public int SerializeRootSignature(RootSignatureDesc* description, D3DRootSignatureVersion version, ref ComPtr<ID3D10Blob> blob, ref ComPtr<ID3D10Blob> errorBlob)
        {
            ID3D10Blob* nativeBlob = null;
            ID3D10Blob* nativeErrorBlob = null;
            int hresult = D3D12NativeLibrary.GetSerializeRootSignature()(description, version, &nativeBlob, &nativeErrorBlob);
            blob.Handle = nativeBlob;
            errorBlob.Handle = nativeErrorBlob;
            return hresult;
        }
    }

    internal unsafe sealed class DxgiApi
    {
        public const uint UsageRenderTargetOutput = 0x20;
        public const uint PresentAllowTearing = 0x200;
        private static readonly DxgiApi instance = new();
        private DxgiApi()
        {
        }

        public static DxgiApi GetApi()
        {
            DxgiNativeLibrary.GetCreateFactory2();
            return instance;
        }

        public int CreateDXGIFactory2(uint flags, out ComPtr<IDXGIFactory4> factory)
        {
            Guid interfaceId = IDXGIFactory4.Guid;
            IDXGIFactory4* nativeFactory = null;
            int hresult = DxgiNativeLibrary.GetCreateFactory2()(flags, &interfaceId, (void**)&nativeFactory);
            factory = default;
            factory.Handle = nativeFactory;
            return hresult;
        }
    }

    internal static unsafe class D3D12ComExtensions
    {
        public static int QueryInterface<TSource, TResult>(this ComPtr<TSource> source, out ComPtr<TResult> result)
            where TSource : unmanaged where TResult : unmanaged
        {
            Guid interfaceId = NativeGuids.Get<TResult>();
            return ComInterop.QueryInterface(source, interfaceId, out result);
        }

        public static int MakeWindowAssociation(this ComPtr<IDXGIFactory4> factory, IntPtr window, uint flags)
        {
            return ((delegate* unmanaged[Stdcall]<IDXGIFactory4*, IntPtr, uint, int>)GetVTable(factory)[8])(factory.Handle, window, flags);
        }

        public static int EnumWarpAdapter(this ComPtr<IDXGIFactory4> factory, out ComPtr<IDXGIAdapter1> adapter)
        {
            Guid id = IDXGIAdapter1.Guid;
            IDXGIAdapter1* result = null;
            int hr = ((delegate* unmanaged[Stdcall]<IDXGIFactory4*, Guid*, IDXGIAdapter1**, int>)GetVTable(factory)[27])(factory.Handle, &id, &result);
            adapter = new() { Handle = result };
            return hr;
        }

        public static int EnumAdapters1(this ComPtr<IDXGIFactory1> factory, uint index, ref ComPtr<IDXGIAdapter1> adapter)
        {
            IDXGIAdapter1* nativeAdapter = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDXGIFactory1*, uint, IDXGIAdapter1**, int>)GetVTable(factory)[12])(factory.Handle, index, &nativeAdapter);
            adapter.Handle = nativeAdapter;
            return hresult;
        }

        public static int CreateSwapChainForHwnd<TDevice, TOutput, TResult>(this ComPtr<IDXGIFactory2> factory, ComPtr<TDevice> device, IntPtr window, SwapChainDesc1* description, SwapChainFullscreenDesc* fullscreenDescription, ComPtr<TOutput> restrictToOutput, ref ComPtr<TResult> swapChain)
            where TDevice : unmanaged where TOutput : unmanaged where TResult : unmanaged
        {
            TResult* nativeSwapChain = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDXGIFactory2*, TDevice*, IntPtr, SwapChainDesc1*, SwapChainFullscreenDesc*, TOutput*, TResult**, int>)GetVTable(factory)[15])(factory.Handle, device.Handle, window, description, fullscreenDescription, restrictToOutput.Handle, &nativeSwapChain);
            swapChain.Handle = nativeSwapChain;
            return hresult;
        }

        public static int CreateSwapChainForCoreWindow(this ComPtr<IDXGIFactory2> factory, ComPtr<ID3D12CommandQueue> queue, nint coreWindow, SwapChainDesc1* description, ref ComPtr<IDXGISwapChain1> swapChain)
        {
            IDXGISwapChain1* nativeSwapChain = null;
            int result = ((delegate* unmanaged[Stdcall]<IDXGIFactory2*, ID3D12CommandQueue*, nint, SwapChainDesc1*, IDXGIOutput*, IDXGISwapChain1**, int>)GetVTable(factory)[16])(factory.Handle, queue.Handle, coreWindow, description, null, &nativeSwapChain);
            swapChain.Handle = nativeSwapChain;
            return result;
        }

        public static int CheckFeatureSupport(this ComPtr<IDXGIFactory5> factory, Feature feature, ref Bool32 data, uint dataSize)
        {
            fixed (Bool32* dataPointer = &data)
            {
                return ((delegate* unmanaged[Stdcall]<IDXGIFactory5*, Feature, void*, uint, int>)GetVTable(factory)[28])(factory.Handle, feature, dataPointer, dataSize);
            }
        }

        public static int EnumAdapterByGpuPreference(this ComPtr<IDXGIFactory6> factory, uint index, GpuPreference preference, out ComPtr<IDXGIAdapter1> adapter)
        {
            Guid interfaceId = IDXGIAdapter1.Guid;
            IDXGIAdapter1* nativeAdapter = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDXGIFactory6*, uint, GpuPreference, Guid*, void**, int>)GetVTable(factory)[29])(factory.Handle, index, preference, &interfaceId, (void**)&nativeAdapter);
            adapter = default;
            adapter.Handle = nativeAdapter;
            return hresult;
        }

        public static int GetDesc1(this ComPtr<IDXGIAdapter1> adapter, ref AdapterDesc1 description)
        {
            fixed (AdapterDesc1* descriptionPointer = &description)
            {
                return ((delegate* unmanaged[Stdcall]<IDXGIAdapter1*, AdapterDesc1*, int>)GetVTable(adapter)[10])(adapter.Handle, descriptionPointer);
            }
        }

        public static int Present(this ComPtr<IDXGISwapChain3> swapChain, uint syncInterval, uint flags)
        {
            return ((delegate* unmanaged[Stdcall]<IDXGISwapChain3*, uint, uint, int>)GetVTable(swapChain)[8])(swapChain.Handle, syncInterval, flags);
        }

        public static int GetBuffer(this ComPtr<IDXGISwapChain3> swapChain, uint index, out ComPtr<ID3D12Resource> resource)
        {
            Guid interfaceId = ID3D12Resource.Guid;
            ID3D12Resource* nativeResource = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDXGISwapChain3*, uint, Guid*, void**, int>)GetVTable(swapChain)[9])(swapChain.Handle, index, &interfaceId, (void**)&nativeResource);
            resource = default;
            resource.Handle = nativeResource;
            return hresult;
        }

        public static int ResizeBuffers(this ComPtr<IDXGISwapChain3> swapChain, uint bufferCount, uint width, uint height, Format format, uint flags)
        {
            return ((delegate* unmanaged[Stdcall]<IDXGISwapChain3*, uint, uint, uint, Format, uint, int>)GetVTable(swapChain)[13])(swapChain.Handle, bufferCount, width, height, format, flags);
        }

        public static uint GetCurrentBackBufferIndex(this ComPtr<IDXGISwapChain3> swapChain)
        {
            return ((delegate* unmanaged[Stdcall]<IDXGISwapChain3*, uint>)GetVTable(swapChain)[36])(swapChain.Handle);
        }

        public static int CreateCommandQueue(this ComPtr<ID3D12Device> device, ref CommandQueueDesc description, out ComPtr<ID3D12CommandQueue> queue)
        {
            Guid interfaceId = ID3D12CommandQueue.Guid;
            ID3D12CommandQueue* nativeQueue = null;
            int hresult;
            fixed (CommandQueueDesc* descriptionPointer = &description)
            {
                hresult = ((delegate* unmanaged[Stdcall]<ID3D12Device*, CommandQueueDesc*, Guid*, void**, int>)GetVTable(device)[8])(device.Handle, descriptionPointer, &interfaceId, (void**)&nativeQueue);
            }

            queue = default;
            queue.Handle = nativeQueue;
            return hresult;
        }

        public static ComPtr<TResult> CreateCommandAllocator<TResult>(this ComPtr<ID3D12Device> device, CommandListType type)
            where TResult : unmanaged
        {
            Guid interfaceId = NativeGuids.Get<TResult>();
            TResult* nativeAllocator = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D12Device*, CommandListType, Guid*, void**, int>)GetVTable(device)[9])(device.Handle, type, &interfaceId, (void**)&nativeAllocator);
            Marshal.ThrowExceptionForHR(hresult);
            ComPtr<TResult> result = default;
            result.Handle = nativeAllocator;
            return result;
        }

        public static int CreateGraphicsPipelineState(this ComPtr<ID3D12Device> device, ref GraphicsPipelineStateDesc description, out ComPtr<ID3D12PipelineState> pipelineState)
        {
            Guid interfaceId = ID3D12PipelineState.Guid;
            ID3D12PipelineState* nativePipelineState = null;
            int hresult;
            fixed (GraphicsPipelineStateDesc* descriptionPointer = &description)
            {
                hresult = ((delegate* unmanaged[Stdcall]<ID3D12Device*, GraphicsPipelineStateDesc*, Guid*, void**, int>)GetVTable(device)[10])(device.Handle, descriptionPointer, &interfaceId, (void**)&nativePipelineState);
            }

            pipelineState = default;
            pipelineState.Handle = nativePipelineState;
            return hresult;
        }

        public static int CreateCommandList<TAllocator, TPipelineState, TResult>(this ComPtr<ID3D12Device> device, uint nodeMask, CommandListType type, ComPtr<TAllocator> allocator, ComPtr<TPipelineState> initialState, out ComPtr<TResult> commandList)
            where TAllocator : unmanaged where TPipelineState : unmanaged where TResult : unmanaged
        {
            Guid interfaceId = NativeGuids.Get<TResult>();
            TResult* nativeCommandList = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D12Device*, uint, CommandListType, TAllocator*, TPipelineState*, Guid*, void**, int>)GetVTable(device)[12])(device.Handle, nodeMask, type, allocator.Handle, initialState.Handle, &interfaceId, (void**)&nativeCommandList);
            commandList = default;
            commandList.Handle = nativeCommandList;
            return hresult;
        }

        public static int CreateDescriptorHeap(this ComPtr<ID3D12Device> device, ref DescriptorHeapDesc description, out ComPtr<ID3D12DescriptorHeap> heap)
        {
            Guid interfaceId = ID3D12DescriptorHeap.Guid;
            ID3D12DescriptorHeap* nativeHeap = null;
            int hresult;
            fixed (DescriptorHeapDesc* descriptionPointer = &description)
            {
                hresult = ((delegate* unmanaged[Stdcall]<ID3D12Device*, DescriptorHeapDesc*, Guid*, void**, int>)GetVTable(device)[14])(device.Handle, descriptionPointer, &interfaceId, (void**)&nativeHeap);
            }

            heap = default;
            heap.Handle = nativeHeap;
            return hresult;
        }

        public static uint GetDescriptorHandleIncrementSize(this ComPtr<ID3D12Device> device, DescriptorHeapType type)
        {
            return ((delegate* unmanaged[Stdcall]<ID3D12Device*, DescriptorHeapType, uint>)GetVTable(device)[15])(device.Handle, type);
        }

        public static int CreateRootSignature(this ComPtr<ID3D12Device> device, uint nodeMask, void* blob, nuint blobLength, out ComPtr<ID3D12RootSignature> rootSignature)
        {
            Guid interfaceId = ID3D12RootSignature.Guid;
            ID3D12RootSignature* nativeRootSignature = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D12Device*, uint, void*, nuint, Guid*, void**, int>)GetVTable(device)[16])(device.Handle, nodeMask, blob, blobLength, &interfaceId, (void**)&nativeRootSignature);
            rootSignature = default;
            rootSignature.Handle = nativeRootSignature;
            return hresult;
        }

        public static void CreateShaderResourceView(this ComPtr<ID3D12Device> device, ComPtr<ID3D12Resource> resource, ref ShaderResourceViewDesc description, CpuDescriptorHandle destination)
        {
            fixed (ShaderResourceViewDesc* descriptionPointer = &description)
            {
                ((delegate* unmanaged[Stdcall]<ID3D12Device*, ID3D12Resource*, ShaderResourceViewDesc*, CpuDescriptorHandle, void>)GetVTable(device)[18])(device.Handle, resource.Handle, descriptionPointer, destination);
            }
        }

        public static void CreateTextureUnorderedAccessView(this ComPtr<ID3D12Device> device, ComPtr<ID3D12Resource> resource, CpuDescriptorHandle destination)
            => ((delegate* unmanaged[Stdcall]<ID3D12Device*, ID3D12Resource*, ID3D12Resource*, void*, CpuDescriptorHandle, void>)GetVTable(device)[19])
                (device.Handle, resource.Handle, null, null, destination);

        public static int CheckDeviceFeature(this ComPtr<ID3D12Device> device, uint feature, void* data, uint size)
            => ((delegate* unmanaged[Stdcall]<ID3D12Device*, uint, void*, uint, int>)GetVTable(device)[13])(device.Handle, feature, data, size);

        public static int CreateComputePipelineState(this ComPtr<ID3D12Device> device, ref ComputePipelineStateDesc desc, out ComPtr<ID3D12PipelineState> state)
        {
            Guid iid = ID3D12PipelineState.Guid;
            ID3D12PipelineState* native = null;
            fixed (ComputePipelineStateDesc* description = &desc)
            {
                int result = ((delegate* unmanaged[Stdcall]<ID3D12Device*, ComputePipelineStateDesc*, Guid*, void**, int>)GetVTable(device)[11])
                    (device.Handle, description, &iid, (void**)&native);
                state = new() { Handle = native };
                return result;
            }
        }

        public static void CreateRenderTargetView(this ComPtr<ID3D12Device> device, ComPtr<ID3D12Resource> resource, RenderTargetViewDesc* description, CpuDescriptorHandle destination)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12Device*, ID3D12Resource*, RenderTargetViewDesc*, CpuDescriptorHandle, void>)GetVTable(device)[20])(device.Handle, resource.Handle, description, destination);
        }

        public static void CreateDepthView(this ComPtr<ID3D12Device> device, ComPtr<ID3D12Resource> depth, CpuDescriptorHandle destination)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12Device*, ID3D12Resource*, void*, CpuDescriptorHandle, void>)GetVTable(device)[21])(device.Handle, depth.Handle, null, destination);
        }

        public static int CreateCommittedResource(this ComPtr<ID3D12Device> device, ref HeapProperties heapProperties, HeapFlags heapFlags, ref ResourceDesc description, ResourceStates initialState, ClearValue* optimizedClearValue, out ComPtr<ID3D12Resource> resource)
        {
            Guid interfaceId = ID3D12Resource.Guid;
            ID3D12Resource* nativeResource = null;
            int hresult;
            fixed (HeapProperties* heapPropertiesPointer = &heapProperties)
            fixed (ResourceDesc* descriptionPointer = &description)
            {
                hresult = ((delegate* unmanaged[Stdcall]<ID3D12Device*, HeapProperties*, HeapFlags, ResourceDesc*, ResourceStates, ClearValue*, Guid*, void**, int>)GetVTable(device)[27])(device.Handle, heapPropertiesPointer, heapFlags, descriptionPointer, initialState, optimizedClearValue, &interfaceId, (void**)&nativeResource);
            }

            resource = default;
            resource.Handle = nativeResource;
            return hresult;
        }

        public static int CreateFence(this ComPtr<ID3D12Device> device, ulong initialValue, FenceFlags flags, out ComPtr<ID3D12Fence> fence)
        {
            Guid interfaceId = ID3D12Fence.Guid;
            ID3D12Fence* nativeFence = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D12Device*, ulong, FenceFlags, Guid*, void**, int>)GetVTable(device)[36])(device.Handle, initialValue, flags, &interfaceId, (void**)&nativeFence);
            fence = default;
            fence.Handle = nativeFence;
            return hresult;
        }

        public static int Reset(this ComPtr<ID3D12CommandAllocator> allocator)
        {
            return ((delegate* unmanaged[Stdcall]<ID3D12CommandAllocator*, int>)GetVTable(allocator)[8])(allocator.Handle);
        }

        public static void ExecuteCommandLists(this ComPtr<ID3D12CommandQueue> queue, uint count, ref ComPtr<ID3D12GraphicsCommandList> commandList)
        {
            fixed (ComPtr<ID3D12GraphicsCommandList>* commandListPointer = &commandList)
            {
                ((delegate* unmanaged[Stdcall]<ID3D12CommandQueue*, uint, ID3D12GraphicsCommandList**, void>)GetVTable(queue)[10])(queue.Handle, count, (ID3D12GraphicsCommandList**)commandListPointer);
            }
        }

        public static int Signal(this ComPtr<ID3D12CommandQueue> queue, ComPtr<ID3D12Fence> fence, ulong value)
        {
            return ((delegate* unmanaged[Stdcall]<ID3D12CommandQueue*, ID3D12Fence*, ulong, int>)GetVTable(queue)[14])(queue.Handle, fence.Handle, value);
        }

        public static CpuDescriptorHandle GetCPUDescriptorHandleForHeapStart(this ComPtr<ID3D12DescriptorHeap> heap)
        {
            // MSVC returns these descriptor handle structs through caller-provided storage for COM methods.
            CpuDescriptorHandle result = default;
            ((delegate* unmanaged[Stdcall]<ID3D12DescriptorHeap*, CpuDescriptorHandle*, CpuDescriptorHandle*>)GetVTable(heap)[9])(heap.Handle, &result);
            return result;
        }

        public static GpuDescriptorHandle GetGPUDescriptorHandleForHeapStart(this ComPtr<ID3D12DescriptorHeap> heap)
        {
            GpuDescriptorHandle result = default;
            ((delegate* unmanaged[Stdcall]<ID3D12DescriptorHeap*, GpuDescriptorHandle*, GpuDescriptorHandle*>)GetVTable(heap)[10])(heap.Handle, &result);
            return result;
        }

        public static ulong GetCompletedValue(this ComPtr<ID3D12Fence> fence)
        {
            return ((delegate* unmanaged[Stdcall]<ID3D12Fence*, ulong>)GetVTable(fence)[8])(fence.Handle);
        }

        public static int SetEventOnCompletion(this ComPtr<ID3D12Fence> fence, ulong value, void* eventHandle)
        {
            return ((delegate* unmanaged[Stdcall]<ID3D12Fence*, ulong, void*, int>)GetVTable(fence)[9])(fence.Handle, value, eventHandle);
        }

        public static int Map(this ComPtr<ID3D12Resource> resource, uint subresource, Range* readRange, void** data)
        {
            return ((delegate* unmanaged[Stdcall]<ID3D12Resource*, uint, Range*, void**, int>)GetVTable(resource)[8])(resource.Handle, subresource, readRange, data);
        }

        public static void Unmap(this ComPtr<ID3D12Resource> resource, uint subresource, Range* writtenRange)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12Resource*, uint, Range*, void>)GetVTable(resource)[9])(resource.Handle, subresource, writtenRange);
        }

        public static ulong GetGPUVirtualAddress(this ComPtr<ID3D12Resource> resource)
        {
            return ((delegate* unmanaged[Stdcall]<ID3D12Resource*, ulong>)GetVTable(resource)[11])(resource.Handle);
        }

        public static int Close(this ComPtr<ID3D12GraphicsCommandList> commandList)
        {
            return ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, int>)GetVTable(commandList)[9])(commandList.Handle);
        }

        public static int Reset<TAllocator, TPipelineState>(this ComPtr<ID3D12GraphicsCommandList> commandList, ComPtr<TAllocator> allocator, ComPtr<TPipelineState> initialState)
            where TAllocator : unmanaged where TPipelineState : unmanaged
        {
            return ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, TAllocator*, TPipelineState*, int>)GetVTable(commandList)[10])(commandList.Handle, allocator.Handle, initialState.Handle);
        }

        public static void DrawInstanced(this ComPtr<ID3D12GraphicsCommandList> commandList, uint vertexCount, uint instanceCount, uint startVertex, uint startInstance)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, uint, uint, uint, uint, void>)GetVTable(commandList)[12])(commandList.Handle, vertexCount, instanceCount, startVertex, startInstance);
        }

        public static void DrawIndexedInstanced(this ComPtr<ID3D12GraphicsCommandList> commandList, uint indexCount, uint instanceCount, uint startIndex, int baseVertex, uint startInstance)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, uint, uint, uint, int, uint, void>)GetVTable(commandList)[13])(commandList.Handle, indexCount, instanceCount, startIndex, baseVertex, startInstance);
        }

        public static void CopyTextureRegion(this ComPtr<ID3D12GraphicsCommandList> commandList, ref TextureCopyLocation destination, uint destinationX, uint destinationY, uint destinationZ, ref TextureCopyLocation source, Box* sourceBox)
        {
            fixed (TextureCopyLocation* destinationPointer = &destination)
            fixed (TextureCopyLocation* sourcePointer = &source)
            {
                ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, TextureCopyLocation*, uint, uint, uint, TextureCopyLocation*, Box*, void>)GetVTable(commandList)[16])(commandList.Handle, destinationPointer, destinationX, destinationY, destinationZ, sourcePointer, sourceBox);
            }
        }

        public static void IASetPrimitiveTopology(this ComPtr<ID3D12GraphicsCommandList> commandList, D3DPrimitiveTopology topology)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, D3DPrimitiveTopology, void>)GetVTable(commandList)[20])(commandList.Handle, topology);
        }

        public static void RSSetViewports(this ComPtr<ID3D12GraphicsCommandList> commandList, uint count, ref Viewport viewport)
        {
            fixed (Viewport* viewportPointer = &viewport)
            {
                ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, uint, Viewport*, void>)GetVTable(commandList)[21])(commandList.Handle, count, viewportPointer);
            }
        }

        public static void RSSetScissorRects(this ComPtr<ID3D12GraphicsCommandList> commandList, uint count, ref Box2D<int> rect)
        {
            fixed (Box2D<int>* rectPointer = &rect)
            {
                ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, uint, Box2D<int>*, void>)GetVTable(commandList)[22])(commandList.Handle, count, rectPointer);
            }
        }

        public static void SetPipelineState(this ComPtr<ID3D12GraphicsCommandList> commandList, ComPtr<ID3D12PipelineState> pipelineState)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, ID3D12PipelineState*, void>)GetVTable(commandList)[25])(commandList.Handle, pipelineState.Handle);
        }

        public static void ResourceBarrier(this ComPtr<ID3D12GraphicsCommandList> commandList, uint count, ref ResourceBarrier barrier)
        {
            fixed (ResourceBarrier* barrierPointer = &barrier)
            {
                ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, uint, ResourceBarrier*, void>)GetVTable(commandList)[26])(commandList.Handle, count, barrierPointer);
            }
        }

        public static void SetDescriptorHeaps(this ComPtr<ID3D12GraphicsCommandList> commandList, uint count, ref ComPtr<ID3D12DescriptorHeap> heap)
        {
            fixed (ComPtr<ID3D12DescriptorHeap>* heapPointer = &heap)
            {
                ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, uint, ID3D12DescriptorHeap**, void>)GetVTable(commandList)[28])(commandList.Handle, count, (ID3D12DescriptorHeap**)heapPointer);
            }
        }

        public static void SetGraphicsRootSignature(this ComPtr<ID3D12GraphicsCommandList> commandList, ComPtr<ID3D12RootSignature> rootSignature)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, ID3D12RootSignature*, void>)GetVTable(commandList)[30])(commandList.Handle, rootSignature.Handle);
        }

        public static void SetComputeRootSignature(this ComPtr<ID3D12GraphicsCommandList> list, ComPtr<ID3D12RootSignature> signature)
            => ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, ID3D12RootSignature*, void>)GetVTable(list)[29])(list.Handle, signature.Handle);

        public static void SetComputeRootDescriptorTable(this ComPtr<ID3D12GraphicsCommandList> list, uint index, GpuDescriptorHandle descriptor)
            => ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, uint, GpuDescriptorHandle, void>)GetVTable(list)[31])(list.Handle, index, descriptor);

        public static void SetComputeRootBuffer(this ComPtr<ID3D12GraphicsCommandList> list, RootParameterType type, uint index, ulong address)
        {
            int method = type switch
            {
                RootParameterType.TypeCbv => 37,
                RootParameterType.TypeSrv => 39,
                RootParameterType.TypeUav => 41,
                _ => throw new ArgumentOutOfRangeException(nameof(type))
            };
            ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, uint, ulong, void>)GetVTable(list)[method])(list.Handle, index, address);
        }

        public static void Dispatch(this ComPtr<ID3D12GraphicsCommandList> list, uint x, uint y, uint z)
            => ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, uint, uint, uint, void>)GetVTable(list)[14])(list.Handle, x, y, z);

        public static void SetGraphicsRootDescriptorTable(this ComPtr<ID3D12GraphicsCommandList> commandList, uint parameterIndex, GpuDescriptorHandle descriptor)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, uint, GpuDescriptorHandle, void>)GetVTable(commandList)[32])(commandList.Handle, parameterIndex, descriptor);
        }

        public static void SetGraphicsRoot32BitConstants(this ComPtr<ID3D12GraphicsCommandList> commandList, uint parameterIndex, uint count, void* data, uint destinationOffset)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, uint, uint, void*, uint, void>)GetVTable(commandList)[36])(commandList.Handle, parameterIndex, count, data, destinationOffset);
        }

        public static void SetGraphicsRootConstantBufferView(this ComPtr<ID3D12GraphicsCommandList> commandList, uint parameterIndex, ulong bufferLocation)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, uint, ulong, void>)GetVTable(commandList)[38])(commandList.Handle, parameterIndex, bufferLocation);
        }

        public static void IASetIndexBuffer(this ComPtr<ID3D12GraphicsCommandList> commandList, ref IndexBufferView view)
        {
            fixed (IndexBufferView* viewPointer = &view)
            {
                ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, IndexBufferView*, void>)GetVTable(commandList)[43])(commandList.Handle, viewPointer);
            }
        }

        public static void IASetVertexBuffers(this ComPtr<ID3D12GraphicsCommandList> commandList, uint startSlot, uint count, ref VertexBufferView view)
        {
            fixed (VertexBufferView* viewPointer = &view)
            {
                ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, uint, uint, VertexBufferView*, void>)GetVTable(commandList)[44])(commandList.Handle, startSlot, count, viewPointer);
            }
        }

        public static void OMSetRenderTargets(this ComPtr<ID3D12GraphicsCommandList> commandList, uint count, ref CpuDescriptorHandle renderTarget, bool singleHandleRange, CpuDescriptorHandle* depthStencil)
        {
            fixed (CpuDescriptorHandle* renderTargetPointer = &renderTarget)
            {
                ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, uint, CpuDescriptorHandle*, int, CpuDescriptorHandle*, void>)GetVTable(commandList)[46])(commandList.Handle, count, renderTargetPointer, singleHandleRange ? 1 : 0, depthStencil);
            }
        }

        public static void CopyBuffer(this ComPtr<ID3D12GraphicsCommandList> commandList, ComPtr<ID3D12Resource> destination, ComPtr<ID3D12Resource> source, ulong bytes)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, ID3D12Resource*, ulong, ID3D12Resource*, ulong, ulong, void>)GetVTable(commandList)[15])(commandList.Handle, destination.Handle, 0, source.Handle, 0, bytes);
        }

        public static void ClearDepthView(this ComPtr<ID3D12GraphicsCommandList> commandList, CpuDescriptorHandle depthView, float depth)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, CpuDescriptorHandle, uint, float, byte, uint, Box2D<int>*, void>)GetVTable(commandList)[47])(commandList.Handle, depthView, 1, depth, 0, 0, null);
        }

        public static void ClearRenderTargetView(this ComPtr<ID3D12GraphicsCommandList> commandList, CpuDescriptorHandle renderTarget, float* color, uint rectCount, Box2D<int>* rects)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, CpuDescriptorHandle, float*, uint, Box2D<int>*, void>)GetVTable(commandList)[48])(commandList.Handle, renderTarget, color, rectCount, rects);
        }

        public static bool SupportsMultisample(this ComPtr<ID3D12Device> device, Format color, Format depth, uint samples)
        {
            var check = (delegate* unmanaged[Stdcall]<ID3D12Device*, int, uint*, uint, int>)GetVTable(device)[13];
            uint* support = stackalloc uint[3] { (uint)color, 0, 0 };
            const uint multisampleResolve = 0x40000;
            if (check(device.Handle, 3, support, 12) < 0 || (support[1] & multisampleResolve) == 0)
                return false;

            uint* quality = stackalloc uint[4] { (uint)color, samples, 0, 0 };
            if (check(device.Handle, 4, quality, 16) < 0 || quality[3] == 0) return false;
            quality[0] = (uint)depth;
            quality[3] = 0;
            return check(device.Handle, 4, quality, 16) >= 0 && quality[3] != 0;
        }

        public static void ResolveColor(this ComPtr<ID3D12GraphicsCommandList> list, ComPtr<ID3D12Resource> destination,
            ComPtr<ID3D12Resource> source, Format format)
        {
            ((delegate* unmanaged[Stdcall]<ID3D12GraphicsCommandList*, ID3D12Resource*, uint, ID3D12Resource*, uint, Format, void>)GetVTable(list)[19])
                (list.Handle, destination.Handle, 0, source.Handle, 0, format);
        }

        private static void** GetVTable<T>(ComPtr<T> value)
            where T : unmanaged
        {
            return *(void***)value.Handle;
        }
    }
}
