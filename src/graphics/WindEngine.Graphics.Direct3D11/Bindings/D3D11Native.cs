using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Direct3D11.Interop;
using System;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Direct3D11.Bindings
{
    internal static unsafe class D3D11NativeLibrary
    {
        private const string LibraryName = "d3d11.dll";
        private static readonly object syncRoot = new();
        private static IntPtr library;
        private static IntPtr createDeviceAndSwapChain;
        public static delegate* unmanaged[Stdcall]<void*, D3DDriverType, void*, uint, D3DFeatureLevel*, uint, uint, SwapChainDesc*, IDXGISwapChain**, ID3D11Device**, D3DFeatureLevel*, ID3D11DeviceContext**, int> GetCreateDeviceAndSwapChain()
        {
            if (createDeviceAndSwapChain == IntPtr.Zero)
            {
                lock (syncRoot)
                {
                    if (createDeviceAndSwapChain == IntPtr.Zero)
                    {
                        if (!NativeLibrary.TryLoad(LibraryName, out IntPtr loadedLibrary) || !NativeLibrary.TryGetExport(loadedLibrary, "D3D11CreateDeviceAndSwapChain", out IntPtr loadedCreateDeviceAndSwapChain))
                        {
                            if (loadedLibrary != IntPtr.Zero)
                            {
                                NativeLibrary.Free(loadedLibrary);
                            }

                            throw new DllNotFoundException($"{LibraryName} or D3D11CreateDeviceAndSwapChain is unavailable.");
                        }

                        library = loadedLibrary;
                        createDeviceAndSwapChain = loadedCreateDeviceAndSwapChain;
                    }
                }
            }

            return (delegate* unmanaged[Stdcall]<void*, D3DDriverType, void*, uint, D3DFeatureLevel*, uint, uint, SwapChainDesc*, IDXGISwapChain**, ID3D11Device**, D3DFeatureLevel*, ID3D11DeviceContext**, int>)createDeviceAndSwapChain;
        }
    }

    internal unsafe sealed class D3D11Api
    {
        public const uint SdkVersion = 7;
        private static readonly D3D11Api instance = new();
        private D3D11Api()
        {
        }

        public static D3D11Api GetApi()
        {
            D3D11NativeLibrary.GetCreateDeviceAndSwapChain();
            return instance;
        }

        public int CreateDeviceAndSwapChain(void* adapter, D3DDriverType driverType, void* software, uint flags, D3DFeatureLevel* featureLevels, uint featureLevelCount, uint sdkVersion, SwapChainDesc* description, IDXGISwapChain** swapChain, ID3D11Device** device, D3DFeatureLevel* selectedFeatureLevel, ID3D11DeviceContext** immediateContext)
        {
            return D3D11NativeLibrary.GetCreateDeviceAndSwapChain()(adapter, driverType, software, flags, featureLevels, featureLevelCount, sdkVersion, description, swapChain, device, selectedFeatureLevel, immediateContext);
        }
    }

    internal static unsafe class D3D11ComExtensions
    {
        public static int Present(this ComPtr<IDXGISwapChain> swapChain, uint syncInterval, uint flags)
        {
            return ((delegate* unmanaged[Stdcall]<IDXGISwapChain*, uint, uint, int>)GetVTable(swapChain)[8])(swapChain.Handle, syncInterval, flags);
        }

        public static ComPtr<T> GetBuffer<T>(this ComPtr<IDXGISwapChain> swapChain, uint index)
            where T : unmanaged
        {
            Guid interfaceId;
            if (typeof(T) == typeof(ID3D11Texture2D))
            {
                interfaceId = ID3D11Texture2D.Guid;
            }
            else
            {
                throw new NotSupportedException($"No native interface ID is registered for {typeof(T).FullName}.");
            }

            T* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDXGISwapChain*, uint, Guid*, void**, int>)GetVTable(swapChain)[9])(swapChain.Handle, index, &interfaceId, (void**)&result);
            Marshal.ThrowExceptionForHR(hresult);
            ComPtr<T> value = default;
            value.Handle = result;
            return value;
        }

        public static int ResizeBuffers(this ComPtr<IDXGISwapChain> swapChain, uint bufferCount, uint width, uint height, Format format, uint flags)
        {
            return ((delegate* unmanaged[Stdcall]<IDXGISwapChain*, uint, uint, uint, Format, uint, int>)GetVTable(swapChain)[13])(swapChain.Handle, bufferCount, width, height, format, flags);
        }

        public static int CreateBuffer(this ComPtr<ID3D11Device> device, ref BufferDesc description, SubresourceData* initialData, ref ComPtr<ID3D11Buffer> buffer)
        {
            ID3D11Buffer* result = null;
            int hresult;
            fixed (BufferDesc* descriptionPointer = &description)
            {
                hresult = ((delegate* unmanaged[Stdcall]<ID3D11Device*, BufferDesc*, SubresourceData*, ID3D11Buffer**, int>)GetVTable(device)[3])(device.Handle, descriptionPointer, initialData, &result);
            }

            buffer.Handle = result;
            return hresult;
        }

        public static int CreateTexture2D(this ComPtr<ID3D11Device> device, ref Texture2DDesc description, SubresourceData* initialData, ref ComPtr<ID3D11Texture2D> texture)
        {
            ID3D11Texture2D* result = null;
            int hresult;
            fixed (Texture2DDesc* descriptionPointer = &description)
            {
                hresult = ((delegate* unmanaged[Stdcall]<ID3D11Device*, Texture2DDesc*, SubresourceData*, ID3D11Texture2D**, int>)GetVTable(device)[5])(device.Handle, descriptionPointer, initialData, &result);
            }

            texture.Handle = result;
            return hresult;
        }

        public static Texture2DDesc GetDescription(this ComPtr<ID3D11Texture2D> texture)
        {
            Texture2DDesc description;
            ((delegate* unmanaged[Stdcall]<ID3D11Texture2D*, Texture2DDesc*, void>)GetVTable(texture)[10])(texture.Handle, &description);
            return description;
        }

        public static int CreateShaderResourceView<TResource>(this ComPtr<ID3D11Device> device, ComPtr<TResource> resource, ShaderResourceViewDesc* description, ref ComPtr<ID3D11ShaderResourceView> view)
            where TResource : unmanaged
        {
            ID3D11ShaderResourceView* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D11Device*, void*, ShaderResourceViewDesc*, ID3D11ShaderResourceView**, int>)GetVTable(device)[7])(device.Handle, resource.Handle, description, &result);
            view.Handle = result;
            return hresult;
        }

        public static int CreateRenderTargetView<TResource>(this ComPtr<ID3D11Device> device, ComPtr<TResource> resource, RenderTargetViewDesc* description, ref ComPtr<ID3D11RenderTargetView> view)
            where TResource : unmanaged
        {
            ID3D11RenderTargetView* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D11Device*, void*, RenderTargetViewDesc*, ID3D11RenderTargetView**, int>)GetVTable(device)[9])(device.Handle, resource.Handle, description, &result);
            view.Handle = result;
            return hresult;
        }

        public static int CreateUnorderedAccessView<T>(this ComPtr<ID3D11Device> device, ComPtr<T> resource,
            UnorderedAccessViewDesc* description, ref ComPtr<ID3D11UnorderedAccessView> view) where T : unmanaged
        {
            ID3D11UnorderedAccessView* result = null;
            int hr = ((delegate* unmanaged[Stdcall]<ID3D11Device*, void*, UnorderedAccessViewDesc*, ID3D11UnorderedAccessView**, int>)GetVTable(device)[8])
                (device.Handle, resource.Handle, description, &result);
            view.Handle = result;
            return hr;
        }

        public static int CreateComputeShader(this ComPtr<ID3D11Device> device, void* bytecode, nuint length, ref ComPtr<ID3D11ComputeShader> shader)
        {
            ID3D11ComputeShader* result = null;
            int hr = ((delegate* unmanaged[Stdcall]<ID3D11Device*, void*, nuint, ID3D11ClassLinkage*, ID3D11ComputeShader**, int>)GetVTable(device)[18])
                (device.Handle, bytecode, length, null, &result);
            shader.Handle = result;
            return hr;
        }

        public static void CSSetShaderResource(this ComPtr<ID3D11DeviceContext> context, uint slot, ID3D11ShaderResourceView* view)
            => ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, uint, ID3D11ShaderResourceView**, void>)GetVTable(context)[67])
                (context.Handle, slot, 1, &view);

        public static void CSSetUnorderedAccessView(this ComPtr<ID3D11DeviceContext> context, uint slot, ID3D11UnorderedAccessView* view)
            => ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, uint, ID3D11UnorderedAccessView**, uint*, void>)GetVTable(context)[68])
                (context.Handle, slot, 1, &view, null);

        public static void CSSetShader(this ComPtr<ID3D11DeviceContext> context, ID3D11ComputeShader* shader)
            => ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, ID3D11ComputeShader*, ID3D11ClassInstance**, uint, void>)GetVTable(context)[69])
                (context.Handle, shader, null, 0);

        public static void CSSetConstantBuffer(this ComPtr<ID3D11DeviceContext> context, uint slot, ID3D11Buffer* buffer)
            => ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, uint, ID3D11Buffer**, void>)GetVTable(context)[71])
                (context.Handle, slot, 1, &buffer);

        public static void Dispatch(this ComPtr<ID3D11DeviceContext> context, uint x, uint y, uint z)
            => ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, uint, uint, void>)GetVTable(context)[41])(context.Handle, x, y, z);

        public static int CreateDepthStencilView(this ComPtr<ID3D11Device> device, ComPtr<ID3D11Texture2D> texture, out ComPtr<ID3D11DepthStencilView> view)
        {
            ID3D11DepthStencilView* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D11Device*, ID3D11Texture2D*, void*, ID3D11DepthStencilView**, int>)GetVTable(device)[10])(device.Handle, texture.Handle, null, &result);
            view = new() { Handle = result };
            return hresult;
        }

        public static int CreateInputLayout(this ComPtr<ID3D11Device> device, InputElementDesc* elements, uint elementCount, void* shaderBytecode, nuint bytecodeLength, ref ComPtr<ID3D11InputLayout> inputLayout)
        {
            ID3D11InputLayout* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D11Device*, InputElementDesc*, uint, void*, nuint, ID3D11InputLayout**, int>)GetVTable(device)[11])(device.Handle, elements, elementCount, shaderBytecode, bytecodeLength, &result);
            inputLayout.Handle = result;
            return hresult;
        }

        public static int CreateVertexShader(this ComPtr<ID3D11Device> device, void* shaderBytecode, nuint bytecodeLength, ComPtr<ID3D11ClassLinkage> classLinkage, ref ComPtr<ID3D11VertexShader> shader)
        {
            ID3D11VertexShader* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D11Device*, void*, nuint, ID3D11ClassLinkage*, ID3D11VertexShader**, int>)GetVTable(device)[12])(device.Handle, shaderBytecode, bytecodeLength, classLinkage.Handle, &result);
            shader.Handle = result;
            return hresult;
        }

        public static int CreatePixelShader(this ComPtr<ID3D11Device> device, void* shaderBytecode, nuint bytecodeLength, ComPtr<ID3D11ClassLinkage> classLinkage, ref ComPtr<ID3D11PixelShader> shader)
        {
            ID3D11PixelShader* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D11Device*, void*, nuint, ID3D11ClassLinkage*, ID3D11PixelShader**, int>)GetVTable(device)[15])(device.Handle, shaderBytecode, bytecodeLength, classLinkage.Handle, &result);
            shader.Handle = result;
            return hresult;
        }

        public static int CreateReadOnlyDepth(this ComPtr<ID3D11Device> device, out ComPtr<ID3D11DepthStencilState> state)
        {
            StencilFace keep = new() { Fail = 1, DepthFail = 1, Pass = 1, Function = 8 };
            DepthStencilDescription desc = new() { DepthEnable = 1, DepthFunction = 2, StencilReadMask = 255, StencilWriteMask = 255, Front = keep, Back = keep };
            ID3D11DepthStencilState* result = null;
            int hr = ((delegate* unmanaged[Stdcall]<ID3D11Device*, DepthStencilDescription*, ID3D11DepthStencilState**, int>)GetVTable(device)[21])(device.Handle, &desc, &result);
            state = new() { Handle = result };
            return hr;
        }

        public static void SetDepthState(this ComPtr<ID3D11DeviceContext> context, ComPtr<ID3D11DepthStencilState> state)
            => ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, ID3D11DepthStencilState*, uint, void>)GetVTable(context)[36])(context.Handle, state.Handle, 0);

        public static int CreateBlendState(this ComPtr<ID3D11Device> device, ref BlendDesc description, ref ComPtr<ID3D11BlendState> blendState)
        {
            ID3D11BlendState* result = null;
            int hresult;
            fixed (BlendDesc* descriptionPointer = &description)
            {
                hresult = ((delegate* unmanaged[Stdcall]<ID3D11Device*, BlendDesc*, ID3D11BlendState**, int>)GetVTable(device)[20])(device.Handle, descriptionPointer, &result);
            }

            blendState.Handle = result;
            return hresult;
        }

        public static int CreateRasterizerState(this ComPtr<ID3D11Device> device, ref RasterizerDesc description, ref ComPtr<ID3D11RasterizerState> rasterizerState)
        {
            ID3D11RasterizerState* result = null;
            int hresult;
            fixed (RasterizerDesc* descriptionPointer = &description)
            {
                hresult = ((delegate* unmanaged[Stdcall]<ID3D11Device*, RasterizerDesc*, ID3D11RasterizerState**, int>)GetVTable(device)[22])(device.Handle, descriptionPointer, &result);
            }

            rasterizerState.Handle = result;
            return hresult;
        }

        public static int CreateSamplerState(this ComPtr<ID3D11Device> device, ref SamplerDesc description, ref ComPtr<ID3D11SamplerState> samplerState)
        {
            ID3D11SamplerState* result = null;
            int hresult;
            fixed (SamplerDesc* descriptionPointer = &description)
            {
                hresult = ((delegate* unmanaged[Stdcall]<ID3D11Device*, SamplerDesc*, ID3D11SamplerState**, int>)GetVTable(device)[23])(device.Handle, descriptionPointer, &result);
            }

            samplerState.Handle = result;
            return hresult;
        }

        // Both feature records contain one BOOL.
        public static bool SupportsFullNpot(this ComPtr<ID3D11Device> device)
            => CheckBooleanFeature(device, 7); // D3D11_FEATURE_D3D9_OPTIONS

        public static bool SupportsCompute4X(this ComPtr<ID3D11Device> device)
            => CheckBooleanFeature(device, 4); // D3D11_FEATURE_D3D10_X_HARDWARE_OPTIONS

        private static bool CheckBooleanFeature(ComPtr<ID3D11Device> device, uint feature)
        {
            int supported = 0;
            var check = (delegate* unmanaged[Stdcall]<ID3D11Device*, uint, void*, uint, int>)GetVTable(device)[33];
            return check(device.Handle, feature, &supported, sizeof(int)) >= 0 && supported != 0;
        }

        public static int CheckFormatSupport(this ComPtr<ID3D11Device> device, Format format, ref uint support)
        {
            fixed (uint* supportPointer = &support)
            {
                return ((delegate* unmanaged[Stdcall]<ID3D11Device*, Format, uint*, int>)GetVTable(device)[29])(device.Handle, format, supportPointer);
            }
        }

        public static int CheckMultisampleQualityLevels(this ComPtr<ID3D11Device> device, Format format, uint samples, out uint qualityLevels)
        {
            fixed (uint* levels = &qualityLevels)
            {
                return ((delegate* unmanaged[Stdcall]<ID3D11Device*, Format, uint, uint*, int>)GetVTable(device)[30])
                    (device.Handle, format, samples, levels);
            }
        }

        public static void VSSetConstantBuffers(this ComPtr<ID3D11DeviceContext> context, uint startSlot, uint count, ref ComPtr<ID3D11Buffer> buffers)
        {
            fixed (ComPtr<ID3D11Buffer>* buffersPointer = &buffers)
            {
                ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, uint, ID3D11Buffer**, void>)GetVTable(context)[7])(context.Handle, startSlot, count, (ID3D11Buffer**)buffersPointer);
            }
        }

        public static void PSSetShaderResources(this ComPtr<ID3D11DeviceContext> context, uint startSlot, uint count, ref ComPtr<ID3D11ShaderResourceView> views)
        {
            fixed (ComPtr<ID3D11ShaderResourceView>* viewsPointer = &views)
            {
                PSSetShaderResources(context, startSlot, count, (ID3D11ShaderResourceView**)viewsPointer);
            }
        }

        public static void PSSetShaderResources(this ComPtr<ID3D11DeviceContext> context, uint startSlot, uint count, ID3D11ShaderResourceView** views)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, uint, ID3D11ShaderResourceView**, void>)GetVTable(context)[8])(context.Handle, startSlot, count, views);
        }

        public static void PSSetShader(this ComPtr<ID3D11DeviceContext> context, ID3D11PixelShader* shader, ID3D11ClassInstance** classInstances, uint classInstanceCount)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, ID3D11PixelShader*, ID3D11ClassInstance**, uint, void>)GetVTable(context)[9])(context.Handle, shader, classInstances, classInstanceCount);
        }

        public static void PSSetSamplers(this ComPtr<ID3D11DeviceContext> context, uint startSlot, uint count, ref ComPtr<ID3D11SamplerState> samplers)
        {
            fixed (ComPtr<ID3D11SamplerState>* samplersPointer = &samplers)
            {
                ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, uint, ID3D11SamplerState**, void>)GetVTable(context)[10])(context.Handle, startSlot, count, (ID3D11SamplerState**)samplersPointer);
            }
        }

        public static void VSSetShader(this ComPtr<ID3D11DeviceContext> context, ID3D11VertexShader* shader, ID3D11ClassInstance** classInstances, uint classInstanceCount)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, ID3D11VertexShader*, ID3D11ClassInstance**, uint, void>)GetVTable(context)[11])(context.Handle, shader, classInstances, classInstanceCount);
        }

        public static void DrawIndexedInstanced(this ComPtr<ID3D11DeviceContext> context, uint indices, uint instances)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, uint, uint, int, uint, void>)GetVTable(context)[20])(context.Handle, indices, instances, 0, 0, 0);
        }

        public static void DrawIndexed(this ComPtr<ID3D11DeviceContext> context, uint indexCount, uint startIndex, int baseVertex)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, uint, int, void>)GetVTable(context)[12])(context.Handle, indexCount, startIndex, baseVertex);
        }

        public static void Draw(this ComPtr<ID3D11DeviceContext> context, uint vertexCount, uint startVertex)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, uint, void>)GetVTable(context)[13])(context.Handle, vertexCount, startVertex);
        }

        public static int Map<TResource>(this ComPtr<ID3D11DeviceContext> context, ComPtr<TResource> resource, uint subresource, Map mapType, uint mapFlags, ref MappedSubresource mappedResource)
            where TResource : unmanaged
        {
            fixed (MappedSubresource* mappedPointer = &mappedResource)
            {
                return ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, void*, uint, Map, uint, MappedSubresource*, int>)GetVTable(context)[14])(context.Handle, resource.Handle, subresource, mapType, mapFlags, mappedPointer);
            }
        }

        public static void Unmap<TResource>(this ComPtr<ID3D11DeviceContext> context, ComPtr<TResource> resource, uint subresource)
            where TResource : unmanaged
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, void*, uint, void>)GetVTable(context)[15])(context.Handle, resource.Handle, subresource);
        }

        public static void PSSetConstantBuffers(this ComPtr<ID3D11DeviceContext> context, uint startSlot, uint count, ref ComPtr<ID3D11Buffer> buffers)
        {
            fixed (ComPtr<ID3D11Buffer>* buffersPointer = &buffers)
            {
                ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, uint, ID3D11Buffer**, void>)GetVTable(context)[16])(context.Handle, startSlot, count, (ID3D11Buffer**)buffersPointer);
            }
        }

        public static void IASetInputLayout(this ComPtr<ID3D11DeviceContext> context, ComPtr<ID3D11InputLayout> inputLayout)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, ID3D11InputLayout*, void>)GetVTable(context)[17])(context.Handle, inputLayout.Handle);
        }

        public static void IASetVertexBuffers(this ComPtr<ID3D11DeviceContext> context, uint startSlot, uint count, ref ComPtr<ID3D11Buffer> buffers, ref uint strides, ref uint offsets)
        {
            fixed (ComPtr<ID3D11Buffer>* buffersPointer = &buffers)
            fixed (uint* stridesPointer = &strides)
            fixed (uint* offsetsPointer = &offsets)
            {
                ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, uint, ID3D11Buffer**, uint*, uint*, void>)GetVTable(context)[18])(context.Handle, startSlot, count, (ID3D11Buffer**)buffersPointer, stridesPointer, offsetsPointer);
            }
        }

        public static void IASetIndexBuffer(this ComPtr<ID3D11DeviceContext> context, ComPtr<ID3D11Buffer> buffer, Format format, uint offset)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, ID3D11Buffer*, Format, uint, void>)GetVTable(context)[19])(context.Handle, buffer.Handle, format, offset);
        }

        public static void IASetPrimitiveTopology(this ComPtr<ID3D11DeviceContext> context, D3DPrimitiveTopology topology)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, D3DPrimitiveTopology, void>)GetVTable(context)[24])(context.Handle, topology);
        }

        public static void OMSetRenderTargets(this ComPtr<ID3D11DeviceContext> context, uint count, ID3D11RenderTargetView** renderTargetViews, ID3D11DepthStencilView* depthStencilView)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, ID3D11RenderTargetView**, ID3D11DepthStencilView*, void>)GetVTable(context)[33])(context.Handle, count, renderTargetViews, depthStencilView);
        }

        public static void OMSetBlendState(this ComPtr<ID3D11DeviceContext> context, ComPtr<ID3D11BlendState> blendState, float* blendFactor, uint sampleMask)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, ID3D11BlendState*, float*, uint, void>)GetVTable(context)[35])(context.Handle, blendState.Handle, blendFactor, sampleMask);
        }

        public static void RSSetState(this ComPtr<ID3D11DeviceContext> context, ComPtr<ID3D11RasterizerState> rasterizerState)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, ID3D11RasterizerState*, void>)GetVTable(context)[43])(context.Handle, rasterizerState.Handle);
        }

        public static void RSSetViewports(this ComPtr<ID3D11DeviceContext> context, uint count, ref Viewport viewports)
        {
            fixed (Viewport* viewportsPointer = &viewports)
            {
                ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, Viewport*, void>)GetVTable(context)[44])(context.Handle, count, viewportsPointer);
            }
        }

        public static void RSSetScissorRects(this ComPtr<ID3D11DeviceContext> context, uint count, ref Box2D<int> rects)
        {
            fixed (Box2D<int>* rectsPointer = &rects)
            {
                ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, uint, Box2D<int>*, void>)GetVTable(context)[45])(context.Handle, count, rectsPointer);
            }
        }

        public static void CopyLevelZero<TResource>(this ComPtr<ID3D11DeviceContext> context, ComPtr<TResource> destination, ComPtr<TResource> source)
            where TResource : unmanaged
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, void*, uint, uint, uint, uint, void*, uint, Box*, void>)GetVTable(context)[46])
                (context.Handle, destination.Handle, 0, 0, 0, 0, source.Handle, 0, null);
        }

        public static void CopyResource<TResource>(this ComPtr<ID3D11DeviceContext> context, ComPtr<TResource> destination, ComPtr<TResource> source)
            where TResource : unmanaged
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, void*, void*, void>)GetVTable(context)[47])(context.Handle, destination.Handle, source.Handle);
        }

        public static void ResolveColor(this ComPtr<ID3D11DeviceContext> context, ComPtr<ID3D11Texture2D> destination,
            ComPtr<ID3D11Texture2D> source, Format format)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, ID3D11Texture2D*, uint, ID3D11Texture2D*, uint, Format, void>)GetVTable(context)[57])
                (context.Handle, destination.Handle, 0, source.Handle, 0, format);
        }

        public static void UpdateSubresource<TResource>(this ComPtr<ID3D11DeviceContext> context, ComPtr<TResource> destination, uint destinationSubresource, Box* destinationBox, void* sourceData, uint sourceRowPitch, uint sourceDepthPitch)
            where TResource : unmanaged
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, void*, uint, Box*, void*, uint, uint, void>)GetVTable(context)[48])(context.Handle, destination.Handle, destinationSubresource, destinationBox, sourceData, sourceRowPitch, sourceDepthPitch);
        }

        public static void ClearRenderTargetView(this ComPtr<ID3D11DeviceContext> context, ComPtr<ID3D11RenderTargetView> renderTargetView, float* color)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, ID3D11RenderTargetView*, float*, void>)GetVTable(context)[50])(context.Handle, renderTargetView.Handle, color);
        }

        public static void ClearDepth(this ComPtr<ID3D11DeviceContext> context, ComPtr<ID3D11DepthStencilView> view, float depth)
        {
            const uint clearDepth = 1;
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, ID3D11DepthStencilView*, uint, float, byte, void>)GetVTable(context)[53])(context.Handle, view.Handle, clearDepth, depth, 0);
        }

        public static void ClearState(this ComPtr<ID3D11DeviceContext> context)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, void>)GetVTable(context)[110])(context.Handle);
        }

        public static void Flush(this ComPtr<ID3D11DeviceContext> context)
        {
            ((delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, void>)GetVTable(context)[111])(context.Handle);
        }

        private static void** GetVTable<T>(ComPtr<T> value)
            where T : unmanaged
        {
            return *(void***)value.Handle;
        }
    }
}
