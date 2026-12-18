using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Direct3D10.Interop;
using System;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Direct3D10.Bindings
{
    internal static unsafe class D3D10ComExtensions
    {
        public static int Present(this ComPtr<IDXGISwapChain> swapChain, uint syncInterval, uint flags)
        {
            return ((delegate* unmanaged[Stdcall]<IDXGISwapChain*, uint, uint, int>)GetVTable(swapChain)[8])(swapChain.Handle, syncInterval, flags);
        }

        public static ComPtr<T> GetBuffer<T>(this ComPtr<IDXGISwapChain> swapChain, uint index)
            where T : unmanaged
        {
            Guid interfaceId;
            if (typeof(T) == typeof(ID3D10Texture2D))
            {
                interfaceId = ID3D10Texture2D.Guid;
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

        // Only ID3D10Device1 has this method. ID3D10Device ends at slot 97.
        public static D3DFeatureLevel GetFeatureLevel1(this ComPtr<ID3D10Device> device)
            => (D3DFeatureLevel)((delegate* unmanaged[Stdcall]<ID3D10Device*, uint>)GetVTable(device)[100])(device.Handle);

        // D3D10 maps resources directly. Buffers return a pointer, textures also return row pitch.
        public static int Map(this ComPtr<ID3D10Buffer> buffer, Map mode, ref MappedSubresource mapped)
        {
            fixed (void** data = &mapped.PData)
                return ((delegate* unmanaged[Stdcall]<ID3D10Buffer*, Map, uint, void**, int>)GetVTable(buffer)[10])(buffer.Handle, mode, 0, data);
        }

        public static void Unmap(this ComPtr<ID3D10Buffer> buffer)
            => ((delegate* unmanaged[Stdcall]<ID3D10Buffer*, void>)GetVTable(buffer)[11])(buffer.Handle);

        public static int Map(this ComPtr<ID3D10Texture2D> texture, Map mode, ref MappedSubresource mapped)
        {
            fixed (MappedSubresource* data = &mapped)
                return ((delegate* unmanaged[Stdcall]<ID3D10Texture2D*, uint, Map, uint, MappedSubresource*, int>)GetVTable(texture)[10])(texture.Handle, 0, mode, 0, data);
        }

        public static void Unmap(this ComPtr<ID3D10Texture2D> texture)
            => ((delegate* unmanaged[Stdcall]<ID3D10Texture2D*, uint, void>)GetVTable(texture)[11])(texture.Handle, 0);

        public static int CreateBuffer(this ComPtr<ID3D10Device> device, ref BufferDesc description, SubresourceData* initialData, ref ComPtr<ID3D10Buffer> buffer)
        {
            ID3D10Buffer* result = null;
            int hresult;
            fixed (BufferDesc* descriptionPointer = &description)
            {
                hresult = ((delegate* unmanaged[Stdcall]<ID3D10Device*, BufferDesc*, SubresourceData*, ID3D10Buffer**, int>)GetVTable(device)[71])(device.Handle, descriptionPointer, initialData, &result);
            }

            buffer.Handle = result;
            return hresult;
        }

        public static int CreateTexture2D(this ComPtr<ID3D10Device> device, ref Texture2DDesc description, SubresourceData* initialData, ref ComPtr<ID3D10Texture2D> texture)
        {
            ID3D10Texture2D* result = null;
            int hresult;
            fixed (Texture2DDesc* descriptionPointer = &description)
            {
                hresult = ((delegate* unmanaged[Stdcall]<ID3D10Device*, Texture2DDesc*, SubresourceData*, ID3D10Texture2D**, int>)GetVTable(device)[73])(device.Handle, descriptionPointer, initialData, &result);
            }

            texture.Handle = result;
            return hresult;
        }

        public static Texture2DDesc GetDescription(this ComPtr<ID3D10Texture2D> texture)
        {
            Texture2DDesc description;
            ((delegate* unmanaged[Stdcall]<ID3D10Texture2D*, Texture2DDesc*, void>)GetVTable(texture)[12])(texture.Handle, &description);
            return description;
        }

        public static int CreateShaderResourceView<TResource>(this ComPtr<ID3D10Device> device, ComPtr<TResource> resource, ShaderResourceViewDesc* description, ref ComPtr<ID3D10ShaderResourceView> view)
            where TResource : unmanaged
        {
            ID3D10ShaderResourceView* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D10Device*, void*, ShaderResourceViewDesc*, ID3D10ShaderResourceView**, int>)GetVTable(device)[75])(device.Handle, resource.Handle, description, &result);
            view.Handle = result;
            return hresult;
        }

        public static int CreateRenderTargetView<TResource>(this ComPtr<ID3D10Device> device, ComPtr<TResource> resource, RenderTargetViewDesc* description, ref ComPtr<ID3D10RenderTargetView> view)
            where TResource : unmanaged
        {
            ID3D10RenderTargetView* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D10Device*, void*, RenderTargetViewDesc*, ID3D10RenderTargetView**, int>)GetVTable(device)[76])(device.Handle, resource.Handle, description, &result);
            view.Handle = result;
            return hresult;
        }

        public static int CreateDepthStencilView(this ComPtr<ID3D10Device> device, ComPtr<ID3D10Texture2D> texture, out ComPtr<ID3D10DepthStencilView> view)
        {
            ID3D10DepthStencilView* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D10Device*, ID3D10Texture2D*, void*, ID3D10DepthStencilView**, int>)GetVTable(device)[77])(device.Handle, texture.Handle, null, &result);
            view = new() { Handle = result };
            return hresult;
        }

        public static int CreateInputLayout(this ComPtr<ID3D10Device> device, InputElementDesc* elements, uint elementCount, void* shaderBytecode, nuint bytecodeLength, ref ComPtr<ID3D10InputLayout> inputLayout)
        {
            ID3D10InputLayout* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D10Device*, InputElementDesc*, uint, void*, nuint, ID3D10InputLayout**, int>)GetVTable(device)[78])(device.Handle, elements, elementCount, shaderBytecode, bytecodeLength, &result);
            inputLayout.Handle = result;
            return hresult;
        }

        public static int CreateVertexShader(this ComPtr<ID3D10Device> device, void* shaderBytecode, nuint bytecodeLength, ref ComPtr<ID3D10VertexShader> shader)
        {
            ID3D10VertexShader* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D10Device*, void*, nuint, ID3D10VertexShader**, int>)GetVTable(device)[79])(device.Handle, shaderBytecode, bytecodeLength, &result);
            shader.Handle = result;
            return hresult;
        }

        public static int CreatePixelShader(this ComPtr<ID3D10Device> device, void* shaderBytecode, nuint bytecodeLength, ref ComPtr<ID3D10PixelShader> shader)
        {
            ID3D10PixelShader* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<ID3D10Device*, void*, nuint, ID3D10PixelShader**, int>)GetVTable(device)[82])(device.Handle, shaderBytecode, bytecodeLength, &result);
            shader.Handle = result;
            return hresult;
        }

        public static int CreateReadOnlyDepth(this ComPtr<ID3D10Device> device, out ComPtr<ID3D10DepthStencilState> state)
        {
            StencilFace keep = new() { Fail = 1, DepthFail = 1, Pass = 1, Function = 8 };
            DepthStencilDescription desc = new() { DepthEnable = 1, DepthFunction = 2, StencilReadMask = 255, StencilWriteMask = 255, Front = keep, Back = keep };
            ID3D10DepthStencilState* result = null;
            int hr = ((delegate* unmanaged[Stdcall]<ID3D10Device*, DepthStencilDescription*, ID3D10DepthStencilState**, int>)GetVTable(device)[84])(device.Handle, &desc, &result);
            state = new() { Handle = result };
            return hr;
        }

        public static void SetDepthState(this ComPtr<ID3D10Device> device, ComPtr<ID3D10DepthStencilState> state)
            => ((delegate* unmanaged[Stdcall]<ID3D10Device*, ID3D10DepthStencilState*, uint, void>)GetVTable(device)[26])(device.Handle, state.Handle, 0);

        public static int CreateBlendState(this ComPtr<ID3D10Device> device, ref BlendDesc description, ref ComPtr<ID3D10BlendState> blendState)
        {
            ID3D10BlendState* result = null;
            int hresult;
            fixed (BlendDesc* descriptionPointer = &description)
            {
                hresult = ((delegate* unmanaged[Stdcall]<ID3D10Device*, BlendDesc*, ID3D10BlendState**, int>)GetVTable(device)[83])(device.Handle, descriptionPointer, &result);
            }

            blendState.Handle = result;
            return hresult;
        }

        public static int CreateRasterizerState(this ComPtr<ID3D10Device> device, ref RasterizerDesc description, ref ComPtr<ID3D10RasterizerState> rasterizerState)
        {
            ID3D10RasterizerState* result = null;
            int hresult;
            fixed (RasterizerDesc* descriptionPointer = &description)
            {
                hresult = ((delegate* unmanaged[Stdcall]<ID3D10Device*, RasterizerDesc*, ID3D10RasterizerState**, int>)GetVTable(device)[85])(device.Handle, descriptionPointer, &result);
            }

            rasterizerState.Handle = result;
            return hresult;
        }

        public static int CreateSamplerState(this ComPtr<ID3D10Device> device, ref SamplerDesc description, ref ComPtr<ID3D10SamplerState> samplerState)
        {
            ID3D10SamplerState* result = null;
            int hresult;
            fixed (SamplerDesc* descriptionPointer = &description)
            {
                hresult = ((delegate* unmanaged[Stdcall]<ID3D10Device*, SamplerDesc*, ID3D10SamplerState**, int>)GetVTable(device)[86])(device.Handle, descriptionPointer, &result);
            }

            samplerState.Handle = result;
            return hresult;
        }

        public static int CheckFormatSupport(this ComPtr<ID3D10Device> device, Format format, ref uint support)
        {
            fixed (uint* supportPointer = &support)
            {
                return ((delegate* unmanaged[Stdcall]<ID3D10Device*, Format, uint*, int>)GetVTable(device)[90])(device.Handle, format, supportPointer);
            }
        }

        public static int CheckMultisampleQualityLevels(this ComPtr<ID3D10Device> device, Format format, uint samples, out uint qualityLevels)
        {
            fixed (uint* levels = &qualityLevels)
            {
                return ((delegate* unmanaged[Stdcall]<ID3D10Device*, Format, uint, uint*, int>)GetVTable(device)[91])
                    (device.Handle, format, samples, levels);
            }
        }

        public static void VSSetConstantBuffers(this ComPtr<ID3D10Device> device, uint startSlot, uint count, ref ComPtr<ID3D10Buffer> buffers)
        {
            fixed (ComPtr<ID3D10Buffer>* buffersPointer = &buffers)
            {
                ((delegate* unmanaged[Stdcall]<ID3D10Device*, uint, uint, ID3D10Buffer**, void>)GetVTable(device)[3])(device.Handle, startSlot, count, (ID3D10Buffer**)buffersPointer);
            }
        }

        public static void PSSetShaderResources(this ComPtr<ID3D10Device> device, uint startSlot, uint count, ref ComPtr<ID3D10ShaderResourceView> views)
        {
            fixed (ComPtr<ID3D10ShaderResourceView>* viewsPointer = &views)
            {
                PSSetShaderResources(device, startSlot, count, (ID3D10ShaderResourceView**)viewsPointer);
            }
        }

        public static void PSSetShaderResources(this ComPtr<ID3D10Device> device, uint startSlot, uint count, ID3D10ShaderResourceView** views)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, uint, uint, ID3D10ShaderResourceView**, void>)GetVTable(device)[4])(device.Handle, startSlot, count, views);
        }

        public static void PSSetShader(this ComPtr<ID3D10Device> device, ID3D10PixelShader* shader)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, ID3D10PixelShader*, void>)GetVTable(device)[5])(device.Handle, shader);
        }

        public static void PSSetSamplers(this ComPtr<ID3D10Device> device, uint startSlot, uint count, ref ComPtr<ID3D10SamplerState> samplers)
        {
            fixed (ComPtr<ID3D10SamplerState>* samplersPointer = &samplers)
            {
                ((delegate* unmanaged[Stdcall]<ID3D10Device*, uint, uint, ID3D10SamplerState**, void>)GetVTable(device)[6])(device.Handle, startSlot, count, (ID3D10SamplerState**)samplersPointer);
            }
        }

        public static void VSSetShader(this ComPtr<ID3D10Device> device, ID3D10VertexShader* shader)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, ID3D10VertexShader*, void>)GetVTable(device)[7])(device.Handle, shader);
        }

        public static void DrawIndexedInstanced(this ComPtr<ID3D10Device> device, uint indices, uint instances)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, uint, uint, uint, int, uint, void>)GetVTable(device)[14])(device.Handle, indices, instances, 0, 0, 0);
        }

        public static void DrawIndexed(this ComPtr<ID3D10Device> device, uint indexCount, uint startIndex, int baseVertex)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, uint, uint, int, void>)GetVTable(device)[8])(device.Handle, indexCount, startIndex, baseVertex);
        }

        public static void Draw(this ComPtr<ID3D10Device> device, uint vertexCount, uint startVertex)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, uint, uint, void>)GetVTable(device)[9])(device.Handle, vertexCount, startVertex);
        }

        public static void PSSetConstantBuffers(this ComPtr<ID3D10Device> device, uint startSlot, uint count, ref ComPtr<ID3D10Buffer> buffers)
        {
            fixed (ComPtr<ID3D10Buffer>* buffersPointer = &buffers)
            {
                ((delegate* unmanaged[Stdcall]<ID3D10Device*, uint, uint, ID3D10Buffer**, void>)GetVTable(device)[10])(device.Handle, startSlot, count, (ID3D10Buffer**)buffersPointer);
            }
        }

        public static void IASetInputLayout(this ComPtr<ID3D10Device> device, ComPtr<ID3D10InputLayout> inputLayout)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, ID3D10InputLayout*, void>)GetVTable(device)[11])(device.Handle, inputLayout.Handle);
        }

        public static void IASetVertexBuffers(this ComPtr<ID3D10Device> device, uint startSlot, uint count, ref ComPtr<ID3D10Buffer> buffers, ref uint strides, ref uint offsets)
        {
            fixed (ComPtr<ID3D10Buffer>* buffersPointer = &buffers)
            fixed (uint* stridesPointer = &strides)
            fixed (uint* offsetsPointer = &offsets)
            {
                ((delegate* unmanaged[Stdcall]<ID3D10Device*, uint, uint, ID3D10Buffer**, uint*, uint*, void>)GetVTable(device)[12])(device.Handle, startSlot, count, (ID3D10Buffer**)buffersPointer, stridesPointer, offsetsPointer);
            }
        }

        public static void IASetIndexBuffer(this ComPtr<ID3D10Device> device, ComPtr<ID3D10Buffer> buffer, Format format, uint offset)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, ID3D10Buffer*, Format, uint, void>)GetVTable(device)[13])(device.Handle, buffer.Handle, format, offset);
        }

        public static void IASetPrimitiveTopology(this ComPtr<ID3D10Device> device, D3DPrimitiveTopology topology)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, D3DPrimitiveTopology, void>)GetVTable(device)[18])(device.Handle, topology);
        }

        public static void OMSetRenderTargets(this ComPtr<ID3D10Device> device, uint count, ID3D10RenderTargetView** renderTargetViews, ID3D10DepthStencilView* depthStencilView)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, uint, ID3D10RenderTargetView**, ID3D10DepthStencilView*, void>)GetVTable(device)[24])(device.Handle, count, renderTargetViews, depthStencilView);
        }

        public static void OMSetBlendState(this ComPtr<ID3D10Device> device, ComPtr<ID3D10BlendState> blendState, float* blendFactor, uint sampleMask)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, ID3D10BlendState*, float*, uint, void>)GetVTable(device)[25])(device.Handle, blendState.Handle, blendFactor, sampleMask);
        }

        public static void RSSetState(this ComPtr<ID3D10Device> device, ComPtr<ID3D10RasterizerState> rasterizerState)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, ID3D10RasterizerState*, void>)GetVTable(device)[29])(device.Handle, rasterizerState.Handle);
        }

        public static void RSSetViewports(this ComPtr<ID3D10Device> device, uint count, ref Viewport viewports)
        {
            fixed (Viewport* viewportsPointer = &viewports)
            {
                ((delegate* unmanaged[Stdcall]<ID3D10Device*, uint, Viewport*, void>)GetVTable(device)[30])(device.Handle, count, viewportsPointer);
            }
        }

        public static void RSSetScissorRects(this ComPtr<ID3D10Device> device, uint count, ref Box2D<int> rects)
        {
            fixed (Box2D<int>* rectsPointer = &rects)
            {
                ((delegate* unmanaged[Stdcall]<ID3D10Device*, uint, Box2D<int>*, void>)GetVTable(device)[31])(device.Handle, count, rectsPointer);
            }
        }

        public static void CopyLevelZero<TResource>(this ComPtr<ID3D10Device> device, ComPtr<TResource> destination, ComPtr<TResource> source)
            where TResource : unmanaged
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, void*, uint, uint, uint, uint, void*, uint, Box*, void>)GetVTable(device)[32])
                (device.Handle, destination.Handle, 0, 0, 0, 0, source.Handle, 0, null);
        }

        public static void CopyResource<TResource>(this ComPtr<ID3D10Device> device, ComPtr<TResource> destination, ComPtr<TResource> source)
            where TResource : unmanaged
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, void*, void*, void>)GetVTable(device)[33])(device.Handle, destination.Handle, source.Handle);
        }

        public static void ResolveColor(this ComPtr<ID3D10Device> device, ComPtr<ID3D10Texture2D> destination,
            ComPtr<ID3D10Texture2D> source, Format format)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, ID3D10Texture2D*, uint, ID3D10Texture2D*, uint, Format, void>)GetVTable(device)[38])
                (device.Handle, destination.Handle, 0, source.Handle, 0, format);
        }

        public static void UpdateSubresource<TResource>(this ComPtr<ID3D10Device> device, ComPtr<TResource> destination, uint destinationSubresource, Box* destinationBox, void* sourceData, uint sourceRowPitch, uint sourceDepthPitch)
            where TResource : unmanaged
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, void*, uint, Box*, void*, uint, uint, void>)GetVTable(device)[34])(device.Handle, destination.Handle, destinationSubresource, destinationBox, sourceData, sourceRowPitch, sourceDepthPitch);
        }

        public static void ClearRenderTargetView(this ComPtr<ID3D10Device> device, ComPtr<ID3D10RenderTargetView> renderTargetView, float* color)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, ID3D10RenderTargetView*, float*, void>)GetVTable(device)[35])(device.Handle, renderTargetView.Handle, color);
        }

        public static void ClearDepth(this ComPtr<ID3D10Device> device, ComPtr<ID3D10DepthStencilView> view, float depth)
        {
            // Pass the unused zero stencil in a full ABI slot for the CLR 2 calli converter.
            const uint clearDepth = 1;
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, ID3D10DepthStencilView*, uint, float, uint, void>)GetVTable(device)[36])(device.Handle, view.Handle, clearDepth, depth, 0);
        }

        public static void ClearState(this ComPtr<ID3D10Device> device)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, void>)GetVTable(device)[69])(device.Handle);
        }

        public static void Flush(this ComPtr<ID3D10Device> device)
        {
            ((delegate* unmanaged[Stdcall]<ID3D10Device*, void>)GetVTable(device)[70])(device.Handle);
        }

        private static void** GetVTable<T>(ComPtr<T> value)
            where T : unmanaged
        {
            return *(void***)value.Handle;
        }
    }
}
