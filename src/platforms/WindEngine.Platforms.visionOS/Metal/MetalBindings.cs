global using ICAMetalDrawable = WindEngine.Graphics.Metal.IMTLDrawable;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Metal
{
    // Handles own one retain. Passing SafeHandle to P/Invoke keeps each argument alive until Metal returns.
    internal abstract class MetalHandle : SafeHandle
    {
        protected MetalHandle(nint value) : base(0, true) => SetHandle(value);
        public override bool IsInvalid => handle == 0;

        [DllImport("__Internal")]
        private static extern void WindMetalRelease(nint value);

        protected override bool ReleaseHandle()
        {
            WindMetalRelease(handle);
            return true;
        }
    }

    internal sealed class MetalArray<T>(Func<nint, T> get)
    {
        public T this[nint index] => get(index);
    }

    internal sealed record NSError(string LocalizedDescription)
    {
        public static NSError? Read(nint message) => message == 0 ? null : new(Marshal.PtrToStringUTF8(message)!);
    }

    internal static class NSThread
    {
#if WIND_VISION_SDK
        public static bool IsMain => UIKit.MainThread.IsMainThread;
#else
        [DllImport("__Internal")]
        private static extern int WindMetalIsMain();
        public static bool IsMain => WindMetalIsMain() != 0;
#endif
    }

    internal sealed class IMTLDevice(nint value) : MetalHandle(value)
    {
        [DllImport("__Internal")]
        private static extern int WindDeviceSupportsFormat(IMTLDevice self, MTLPixelFormat format);
        internal bool SupportsFormat(MTLPixelFormat format) => WindDeviceSupportsFormat(this, format) != 0;

        [DllImport("__Internal")]
        private static extern ulong WindDeviceRecommendedMaxWorkingSetSize(IMTLDevice self);
        public ulong RecommendedMaxWorkingSetSize => WindDeviceRecommendedMaxWorkingSetSize(this);
        [DllImport("__Internal")]
        private static extern ulong WindDeviceCurrentAllocatedSize(IMTLDevice self);
        public ulong CurrentAllocatedSize => WindDeviceCurrentAllocatedSize(this);
        [DllImport("__Internal")]
        private static extern MTLSize WindDeviceMaxThreadsPerThreadgroup(IMTLDevice self);
        public MTLSize MaxThreadsPerThreadgroup => WindDeviceMaxThreadsPerThreadgroup(this);
        [DllImport("__Internal")]
        private static extern int WindDeviceSupportsFamily(IMTLDevice self, MTLGpuFamily family);
        public bool SupportsFamily(MTLGpuFamily family) => WindDeviceSupportsFamily(this, family) != 0;
        [DllImport("__Internal")]
        private static extern int WindDeviceSupportsTextureSampleCount(IMTLDevice self, nuint count);
        public bool SupportsTextureSampleCount(nuint count) => WindDeviceSupportsTextureSampleCount(this, count) != 0;
        [DllImport("__Internal")]
        private static extern nint WindDeviceCreateCommandQueue(IMTLDevice self);
        public IMTLCommandQueue? CreateCommandQueue()
        {
            nint handle = WindDeviceCreateCommandQueue(this);
            return handle == 0 ? null : new(handle);
        }
        [DllImport("__Internal")]
        private static extern nint WindDeviceCreateBuffer(IMTLDevice self, nuint size, MTLResourceOptions options);
        public IMTLBuffer? CreateBuffer(nuint size, MTLResourceOptions options)
        {
            nint handle = WindDeviceCreateBuffer(this, size, options);
            return handle == 0 ? null : new(handle);
        }
        [DllImport("__Internal")]
        private static extern nint WindDeviceCreateTexture(IMTLDevice self, MTLTextureDescriptor descriptor);
        public IMTLTexture? CreateTexture(MTLTextureDescriptor descriptor)
        {
            nint handle = WindDeviceCreateTexture(this, descriptor);
            return handle == 0 ? null : new(handle);
        }
        [DllImport("__Internal")]
        private static extern nint WindDeviceCreateLibrary(IMTLDevice self, string source, MTLCompileOptions options, out nint message);
        public IMTLLibrary? CreateLibrary(string source, MTLCompileOptions options, out NSError? error)
        {
            nint handle = WindDeviceCreateLibrary(this, source, options, out nint message);
            error = NSError.Read(message);
            return handle == 0 ? null : new(handle);
        }
        [DllImport("__Internal")]
        private static extern nint WindDeviceCreateRenderPipelineState(IMTLDevice self, MTLRenderPipelineDescriptor descriptor, out nint message);
        public IMTLRenderPipelineState? CreateRenderPipelineState(MTLRenderPipelineDescriptor descriptor, out NSError? error)
        {
            nint handle = WindDeviceCreateRenderPipelineState(this, descriptor, out nint message);
            error = NSError.Read(message);
            return handle == 0 ? null : new(handle);
        }
        [DllImport("__Internal")]
        private static extern nint WindDeviceCreateComputePipelineState(IMTLDevice self, IMTLFunction function, out nint message);
        public IMTLComputePipelineState? CreateComputePipelineState(IMTLFunction function, out NSError? error)
        {
            nint handle = WindDeviceCreateComputePipelineState(this, function, out nint message);
            error = NSError.Read(message);
            return handle == 0 ? null : new(handle);
        }
        [DllImport("__Internal")]
        private static extern nint WindDeviceCreateDepthStencilState(IMTLDevice self, MTLDepthStencilDescriptor descriptor);
        public IMTLDepthStencilState? CreateDepthStencilState(MTLDepthStencilDescriptor descriptor)
        {
            nint handle = WindDeviceCreateDepthStencilState(this, descriptor);
            return handle == 0 ? null : new(handle);
        }
        [DllImport("__Internal")]
        private static extern nint WindDeviceCreateSamplerState(IMTLDevice self, MTLSamplerDescriptor descriptor);
        public IMTLSamplerState? CreateSamplerState(MTLSamplerDescriptor descriptor)
        {
            nint handle = WindDeviceCreateSamplerState(this, descriptor);
            return handle == 0 ? null : new(handle);
        }
    }

    internal sealed class IMTLLibrary(nint value) : MetalHandle(value)
    {
        [DllImport("__Internal")]
        private static extern nint WindLibraryCreateFunction(IMTLLibrary self, string name);
        public IMTLFunction? CreateFunction(string name)
        {
            nint handle = WindLibraryCreateFunction(this, name);
            return handle == 0 ? null : new(handle);
        }
    }

    internal sealed class IMTLFunction(nint value) : MetalHandle(value);

    internal sealed class IMTLDepthStencilState(nint value) : MetalHandle(value);

    internal sealed class IMTLRenderPipelineState(nint value) : MetalHandle(value);

    internal sealed class IMTLSamplerState(nint value) : MetalHandle(value);

    internal sealed class IMTLComputePipelineState(nint value) : MetalHandle(value)
    {
        [DllImport("__Internal")]
        private static extern nuint WindComputePipelineStateMaxTotalThreadsPerThreadgroup(IMTLComputePipelineState self);
        public nuint MaxTotalThreadsPerThreadgroup => WindComputePipelineStateMaxTotalThreadsPerThreadgroup(this);
    }

    internal sealed class IMTLBuffer(nint value) : MetalHandle(value)
    {
        [DllImport("__Internal")]
        private static extern nint WindBufferContents(IMTLBuffer self);
        public nint Contents => WindBufferContents(this);
        [DllImport("__Internal")]
        private static extern nuint WindBufferLength(IMTLBuffer self);
        public nuint Length => WindBufferLength(this);
    }

    internal sealed class IMTLTexture(nint value) : MetalHandle(value)
    {
        [DllImport("__Internal")]
        private static extern nuint WindTextureWidth(IMTLTexture self);
        public nuint Width => WindTextureWidth(this);
        [DllImport("__Internal")]
        private static extern nuint WindTextureHeight(IMTLTexture self);
        public nuint Height => WindTextureHeight(this);
        [DllImport("__Internal")]
        private static extern void WindTextureReplaceRegion(IMTLTexture self, MTLRegion region, nuint level, nint bytes, nuint pitch);
        public void ReplaceRegion(MTLRegion region, nuint level, nint bytes, nuint pitch) => WindTextureReplaceRegion(this, region, level, bytes, pitch);
    }

    internal sealed class MTKView(nint value) : MetalHandle(value)
    {
        [DllImport("__Internal")]
        private static extern nint WindMTKViewCurrentDrawable(MTKView self);
        public IMTLDrawable? CurrentDrawable
        {
            get
            {
                nint handle = WindMTKViewCurrentDrawable(this);
                return handle == 0 ? null : new(handle);
            }
        }
        [DllImport("__Internal")]
        private static extern nint WindMTKViewDevice(MTKView self);
        public IMTLDevice? Device
        {
            get
            {
                nint handle = WindMTKViewDevice(this);
                return handle == 0 ? null : new(handle);
            }
        }
    }

    internal sealed class IMTLDrawable(nint value) : MetalHandle(value)
    {
        [DllImport("__Internal")]
        private static extern nint WindDrawableTexture(IMTLDrawable self);
        public IMTLTexture? Texture
        {
            get
            {
                nint handle = WindDrawableTexture(this);
                return handle == 0 ? null : new(handle);
            }
        }
    }

    internal sealed class IMTLCommandQueue(nint value) : MetalHandle(value)
    {
        [DllImport("__Internal")]
        private static extern nint WindCommandQueueCommandBuffer(IMTLCommandQueue self);
        public IMTLCommandBuffer? CommandBuffer()
        {
            nint handle = WindCommandQueueCommandBuffer(this);
            return handle == 0 ? null : new(handle);
        }
    }

    internal sealed class IMTLCommandBuffer(nint value) : MetalHandle(value)
    {
        [DllImport("__Internal")]
        private static extern nint WindCommandBufferBlitCommandEncoder(IMTLCommandBuffer self);
        public IMTLBlitCommandEncoder? BlitCommandEncoder
        {
            get
            {
                nint handle = WindCommandBufferBlitCommandEncoder(this);
                return handle == 0 ? null : new(handle);
            }
        }
        [DllImport("__Internal")]
        private static extern nint WindCommandBufferComputeCommandEncoder(IMTLCommandBuffer self);
        public IMTLComputeCommandEncoder? ComputeCommandEncoder
        {
            get
            {
                nint handle = WindCommandBufferComputeCommandEncoder(this);
                return handle == 0 ? null : new(handle);
            }
        }
        [DllImport("__Internal")]
        private static extern MTLCommandBufferStatus WindCommandBufferStatus(IMTLCommandBuffer self);
        public MTLCommandBufferStatus Status => WindCommandBufferStatus(this);
        [DllImport("__Internal")]
        private static extern nint WindCommandBufferCreateRenderCommandEncoder(IMTLCommandBuffer self, MTLRenderPassDescriptor descriptor);
        public IMTLRenderCommandEncoder? CreateRenderCommandEncoder(MTLRenderPassDescriptor descriptor)
        {
            nint handle = WindCommandBufferCreateRenderCommandEncoder(this, descriptor);
            return handle == 0 ? null : new(handle);
        }
        [DllImport("__Internal")]
        private static extern void WindCommandBufferPresentDrawable(IMTLCommandBuffer self, IMTLDrawable drawable);
        public void PresentDrawable(IMTLDrawable drawable) => WindCommandBufferPresentDrawable(this, drawable);
        [DllImport("__Internal")]
        private static extern void WindCommandBufferCommit(IMTLCommandBuffer self);
        public void Commit() => WindCommandBufferCommit(this);
        [DllImport("__Internal")]
        private static extern void WindCommandBufferWaitUntilCompleted(IMTLCommandBuffer self);
        public void WaitUntilCompleted() => WindCommandBufferWaitUntilCompleted(this);
        [DllImport("__Internal")]
        private static extern nint WindMetalError(IMTLCommandBuffer command);
        public NSError? Error => NSError.Read(WindMetalError(this));

        [DllImport("__Internal")]
        private static extern unsafe void WindMetalCompleted(IMTLCommandBuffer command, delegate* unmanaged<nint, void> callback, nint context);

        public unsafe void AddCompletedHandler(Action<IMTLCommandBuffer> callback)
        {
            GCHandle context = GCHandle.Alloc((Action)(() => callback(this)));
            WindMetalCompleted(this, &Complete, GCHandle.ToIntPtr(context));
        }

        [UnmanagedCallersOnly]
        private static void Complete(nint context)
        {
            GCHandle handle = GCHandle.FromIntPtr(context);
            Action callback = (Action)handle.Target!;
            handle.Free();
            callback();
        }
    }

    internal sealed class IMTLRenderCommandEncoder(nint value) : MetalHandle(value)
    {
        [DllImport("__Internal")]
        private static extern void WindRenderCommandEncoderSetViewport(IMTLRenderCommandEncoder self, MTLViewport value);
        public void SetViewport(MTLViewport value) => WindRenderCommandEncoderSetViewport(this, value);
        [DllImport("__Internal")]
        private static extern void WindRenderCommandEncoderSetScissorRect(IMTLRenderCommandEncoder self, MTLScissorRect value);
        public void SetScissorRect(MTLScissorRect value) => WindRenderCommandEncoderSetScissorRect(this, value);
        [DllImport("__Internal")]
        private static extern void WindRenderCommandEncoderSetDepthStencilState(IMTLRenderCommandEncoder self, IMTLDepthStencilState value);
        public void SetDepthStencilState(IMTLDepthStencilState value) => WindRenderCommandEncoderSetDepthStencilState(this, value);
        [DllImport("__Internal")]
        private static extern void WindRenderCommandEncoderSetRenderPipelineState(IMTLRenderCommandEncoder self, IMTLRenderPipelineState value);
        public void SetRenderPipelineState(IMTLRenderPipelineState value) => WindRenderCommandEncoderSetRenderPipelineState(this, value);
        [DllImport("__Internal")]
        private static extern void WindRenderCommandEncoderSetVertexBuffer(IMTLRenderCommandEncoder self, IMTLBuffer buffer, nuint offset, nuint slot);
        public void SetVertexBuffer(IMTLBuffer buffer, nuint offset, nuint slot) => WindRenderCommandEncoderSetVertexBuffer(this, buffer, offset, slot);
        [DllImport("__Internal")]
        private static extern void WindRenderCommandEncoderSetFragmentTexture(IMTLRenderCommandEncoder self, IMTLTexture texture, nuint slot);
        public void SetFragmentTexture(IMTLTexture texture, nuint slot) => WindRenderCommandEncoderSetFragmentTexture(this, texture, slot);
        [DllImport("__Internal")]
        private static extern void WindRenderCommandEncoderSetFragmentSamplerState(IMTLRenderCommandEncoder self, IMTLSamplerState sampler, nuint slot);
        public void SetFragmentSamplerState(IMTLSamplerState sampler, nuint slot) => WindRenderCommandEncoderSetFragmentSamplerState(this, sampler, slot);
        [DllImport("__Internal")]
        private static extern void WindRenderCommandEncoderSetVertexBytes(IMTLRenderCommandEncoder self, nint bytes, nuint length, nuint slot);
        public void SetVertexBytes(nint bytes, nuint length, nuint slot) => WindRenderCommandEncoderSetVertexBytes(this, bytes, length, slot);
        [DllImport("__Internal")]
        private static extern void WindRenderCommandEncoderSetFragmentBytes(IMTLRenderCommandEncoder self, nint bytes, nuint length, nuint slot);
        public void SetFragmentBytes(nint bytes, nuint length, nuint slot) => WindRenderCommandEncoderSetFragmentBytes(this, bytes, length, slot);
        [DllImport("__Internal")]
        private static extern void WindRenderCommandEncoderDrawIndexedPrimitives(IMTLRenderCommandEncoder self, MTLPrimitiveType type, nuint count, MTLIndexType indices, IMTLBuffer buffer, nuint offset, nuint instances);
        public void DrawIndexedPrimitives(MTLPrimitiveType type, nuint count, MTLIndexType indices, IMTLBuffer buffer, nuint offset, nuint instances = 1) => WindRenderCommandEncoderDrawIndexedPrimitives(this, type, count, indices, buffer, offset, instances);
        [DllImport("__Internal")]
        private static extern void WindRenderCommandEncoderDrawPrimitives(IMTLRenderCommandEncoder self, MTLPrimitiveType type, nuint first, nuint count);
        public void DrawPrimitives(MTLPrimitiveType type, nuint first, nuint count) => WindRenderCommandEncoderDrawPrimitives(this, type, first, count);
        [DllImport("__Internal")]
        private static extern void WindRenderCommandEncoderEndEncoding(IMTLRenderCommandEncoder self);
        public void EndEncoding() => WindRenderCommandEncoderEndEncoding(this);
    }

    internal sealed class IMTLComputeCommandEncoder(nint value) : MetalHandle(value)
    {
        [DllImport("__Internal")]
        private static extern void WindComputeCommandEncoderSetComputePipelineState(IMTLComputeCommandEncoder self, IMTLComputePipelineState state);
        public void SetComputePipelineState(IMTLComputePipelineState state) => WindComputeCommandEncoderSetComputePipelineState(this, state);
        [DllImport("__Internal")]
        private static extern void WindComputeCommandEncoderSetTexture(IMTLComputeCommandEncoder self, IMTLTexture texture, nuint index);
        public void SetTexture(IMTLTexture texture, nuint index) => WindComputeCommandEncoderSetTexture(this, texture, index);
        [DllImport("__Internal")]
        private static extern void WindComputeCommandEncoderSetBuffer(IMTLComputeCommandEncoder self, IMTLBuffer buffer, nuint offset, nuint index);
        public void SetBuffer(IMTLBuffer buffer, nuint offset, nuint index) => WindComputeCommandEncoderSetBuffer(this, buffer, offset, index);
        [DllImport("__Internal")]
        private static extern void WindComputeCommandEncoderDispatchThreadgroups(IMTLComputeCommandEncoder self, MTLSize count, MTLSize size);
        public void DispatchThreadgroups(MTLSize count, MTLSize size) => WindComputeCommandEncoderDispatchThreadgroups(this, count, size);
        [DllImport("__Internal")]
        private static extern void WindComputeCommandEncoderEndEncoding(IMTLComputeCommandEncoder self);
        public void EndEncoding() => WindComputeCommandEncoderEndEncoding(this);
    }

    internal sealed class IMTLBlitCommandEncoder(nint value) : MetalHandle(value)
    {
        [DllImport("__Internal")]
        private static extern void WindBlitCommandEncoderCopyFromBuffer(IMTLBlitCommandEncoder self, IMTLBuffer src, nuint offset, IMTLBuffer dest, nuint dst, nuint size);
        public void CopyFromBuffer(IMTLBuffer src, nuint offset, IMTLBuffer dest, nuint dst, nuint size) => WindBlitCommandEncoderCopyFromBuffer(this, src, offset, dest, dst, size);
        [DllImport("__Internal")]
        private static extern void WindBlitCommandEncoderCopyFromBufferToTexture(IMTLBlitCommandEncoder self, IMTLBuffer src, nuint offset, nuint row, nuint image, MTLSize size, IMTLTexture dest, nuint slice, nuint level, MTLOrigin origin);
        public void CopyFromBuffer(IMTLBuffer src, nuint offset, nuint row, nuint image, MTLSize size, IMTLTexture dest, nuint slice, nuint level, MTLOrigin origin) => WindBlitCommandEncoderCopyFromBufferToTexture(this, src, offset, row, image, size, dest, slice, level, origin);
        [DllImport("__Internal")]
        private static extern void WindBlitCommandEncoderCopyFromTexture(IMTLBlitCommandEncoder self, IMTLTexture src, nuint slice, nuint level, MTLOrigin origin, MTLSize size, IMTLBuffer dest, nuint offset, nuint row, nuint image);
        public void CopyFromTexture(IMTLTexture src, nuint slice, nuint level, MTLOrigin origin, MTLSize size, IMTLBuffer dest, nuint offset, nuint row, nuint image) => WindBlitCommandEncoderCopyFromTexture(this, src, slice, level, origin, size, dest, offset, row, image);
        [DllImport("__Internal")]
        private static extern void WindBlitCommandEncoderEndEncoding(IMTLBlitCommandEncoder self);
        public void EndEncoding() => WindBlitCommandEncoderEndEncoding(this);
    }

    internal sealed class MTLTextureDescriptor(nint value) : MetalHandle(value)
    {
        [DllImport("__Internal")]
        private static extern nint WindTextureDescriptorCreateTexture2DDescriptor(MTLPixelFormat format, nuint width, nuint height, int mipmaps);
        public static MTLTextureDescriptor? CreateTexture2DDescriptor(MTLPixelFormat format, nuint width, nuint height, bool mipmaps)
        {
            nint handle = WindTextureDescriptorCreateTexture2DDescriptor(format, width, height, mipmaps ? 1 : 0);
            return handle == 0 ? null : new(handle);
        }
        [DllImport("__Internal")]
        private static extern void WindTextureDescriptorSetMipmapLevelCount(MTLTextureDescriptor self, nuint value);
        public nuint MipmapLevelCount { set => WindTextureDescriptorSetMipmapLevelCount(this, value); }
        [DllImport("__Internal")]
        private static extern void WindTextureDescriptorSetStorageMode(MTLTextureDescriptor self, MTLStorageMode value);
        public MTLStorageMode StorageMode { set => WindTextureDescriptorSetStorageMode(this, value); }
        [DllImport("__Internal")]
        private static extern MTLTextureUsage WindTextureDescriptorGetUsage(MTLTextureDescriptor self);
        [DllImport("__Internal")]
        private static extern void WindTextureDescriptorSetUsage(MTLTextureDescriptor self, MTLTextureUsage value);
        public MTLTextureUsage Usage { get => WindTextureDescriptorGetUsage(this); set => WindTextureDescriptorSetUsage(this, value); }
        [DllImport("__Internal")]
        private static extern void WindTextureDescriptorSetTextureType(MTLTextureDescriptor self, MTLTextureType value);
        public MTLTextureType TextureType { set => WindTextureDescriptorSetTextureType(this, value); }
        [DllImport("__Internal")]
        private static extern void WindTextureDescriptorSetSampleCount(MTLTextureDescriptor self, nuint value);
        public nuint SampleCount { set => WindTextureDescriptorSetSampleCount(this, value); }
    }

    internal sealed class MTLCompileOptions() : MetalHandle(WindNewMTLCompileOptions())
    {
        [DllImport("__Internal")]
        private static extern nint WindNewMTLCompileOptions();
    }

    internal sealed class MTLDepthStencilDescriptor() : MetalHandle(WindNewMTLDepthStencilDescriptor())
    {
        [DllImport("__Internal")]
        private static extern nint WindNewMTLDepthStencilDescriptor();
        [DllImport("__Internal")]
        private static extern void WindDepthStencilDescriptorSetDepthCompareFunction(MTLDepthStencilDescriptor self, MTLCompareFunction value);
        public MTLCompareFunction DepthCompareFunction { set => WindDepthStencilDescriptorSetDepthCompareFunction(this, value); }
        [DllImport("__Internal")]
        private static extern void WindDepthStencilDescriptorSetDepthWriteEnabled(MTLDepthStencilDescriptor self, int value);
        public bool DepthWriteEnabled { set => WindDepthStencilDescriptorSetDepthWriteEnabled(this, value ? 1 : 0); }
    }

    internal sealed class MTLSamplerDescriptor() : MetalHandle(WindNewMTLSamplerDescriptor())
    {
        [DllImport("__Internal")]
        private static extern nint WindNewMTLSamplerDescriptor();
        [DllImport("__Internal")]
        private static extern void WindSamplerDescriptorSetMinFilter(MTLSamplerDescriptor self, MTLSamplerMinMagFilter value);
        public MTLSamplerMinMagFilter MinFilter { set => WindSamplerDescriptorSetMinFilter(this, value); }
        [DllImport("__Internal")]
        private static extern void WindSamplerDescriptorSetMagFilter(MTLSamplerDescriptor self, MTLSamplerMinMagFilter value);
        public MTLSamplerMinMagFilter MagFilter { set => WindSamplerDescriptorSetMagFilter(this, value); }
        [DllImport("__Internal")]
        private static extern void WindSamplerDescriptorSetMipFilter(MTLSamplerDescriptor self, MTLSamplerMipFilter value);
        public MTLSamplerMipFilter MipFilter { set => WindSamplerDescriptorSetMipFilter(this, value); }
        [DllImport("__Internal")]
        private static extern void WindSamplerDescriptorSetSAddressMode(MTLSamplerDescriptor self, MTLSamplerAddressMode value);
        public MTLSamplerAddressMode SAddressMode { set => WindSamplerDescriptorSetSAddressMode(this, value); }
        [DllImport("__Internal")]
        private static extern void WindSamplerDescriptorSetTAddressMode(MTLSamplerDescriptor self, MTLSamplerAddressMode value);
        public MTLSamplerAddressMode TAddressMode { set => WindSamplerDescriptorSetTAddressMode(this, value); }
        [DllImport("__Internal")]
        private static extern void WindSamplerDescriptorSetNormalizedCoordinates(MTLSamplerDescriptor self, int value);
        public bool NormalizedCoordinates { set => WindSamplerDescriptorSetNormalizedCoordinates(this, value ? 1 : 0); }
    }

    internal sealed class MTLVertexDescriptor() : MetalHandle(WindNewMTLVertexDescriptor())
    {
        [DllImport("__Internal")]
        private static extern nint WindNewMTLVertexDescriptor();
        public MetalArray<MetalVertexAttribute> Attributes => new(index => new(this, index));
        public MetalArray<MetalLayout> Layouts => new(index => new(this, index));
    }

    internal sealed class MetalVertexAttribute(MTLVertexDescriptor owner, nint index)
    {
        [DllImport("__Internal")]
        private static extern void WindMetalVertexAttributeSetFormat(MTLVertexDescriptor self, nint index, MTLVertexFormat value);
        public MTLVertexFormat Format { set => WindMetalVertexAttributeSetFormat(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindMetalVertexAttributeSetOffset(MTLVertexDescriptor self, nint index, nuint value);
        public nuint Offset { set => WindMetalVertexAttributeSetOffset(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindMetalVertexAttributeSetBufferIndex(MTLVertexDescriptor self, nint index, nuint value);
        public nuint BufferIndex { set => WindMetalVertexAttributeSetBufferIndex(owner, index, value); }
    }

    internal sealed class MetalLayout(MTLVertexDescriptor owner, nint index)
    {
        [DllImport("__Internal")]
        private static extern void WindMetalLayoutSetStepFunction(MTLVertexDescriptor self, nint index, MTLVertexStepFunction value);
        public MTLVertexStepFunction StepFunction { set => WindMetalLayoutSetStepFunction(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindMetalLayoutSetStride(MTLVertexDescriptor self, nint index, nuint value);
        public nuint Stride { set => WindMetalLayoutSetStride(owner, index, value); }
    }

    internal sealed class MTLRenderPipelineDescriptor() : MetalHandle(WindNewMTLRenderPipelineDescriptor())
    {
        [DllImport("__Internal")]
        private static extern nint WindNewMTLRenderPipelineDescriptor();
        [DllImport("__Internal")]
        private static extern void WindRenderPipelineDescriptorSetVertexFunction(MTLRenderPipelineDescriptor self, IMTLFunction value);
        public IMTLFunction VertexFunction { set => WindRenderPipelineDescriptorSetVertexFunction(this, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPipelineDescriptorSetFragmentFunction(MTLRenderPipelineDescriptor self, IMTLFunction value);
        public IMTLFunction FragmentFunction { set => WindRenderPipelineDescriptorSetFragmentFunction(this, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPipelineDescriptorSetRasterSampleCount(MTLRenderPipelineDescriptor self, nuint value);
        public nuint RasterSampleCount { set => WindRenderPipelineDescriptorSetRasterSampleCount(this, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPipelineDescriptorSetVertexDescriptor(MTLRenderPipelineDescriptor self, MTLVertexDescriptor value);
        public MTLVertexDescriptor VertexDescriptor { set => WindRenderPipelineDescriptorSetVertexDescriptor(this, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPipelineDescriptorSetDepthAttachmentPixelFormat(MTLRenderPipelineDescriptor self, MTLPixelFormat value);
        public MTLPixelFormat DepthAttachmentPixelFormat { set => WindRenderPipelineDescriptorSetDepthAttachmentPixelFormat(this, value); }
        public MetalArray<MTLRenderPipelineColorAttachmentDescriptor> ColorAttachments => new(index => new(this, index));
    }

    internal sealed class MTLRenderPipelineColorAttachmentDescriptor(MTLRenderPipelineDescriptor owner, nint index)
    {
        [DllImport("__Internal")]
        private static extern void WindRenderPipelineColorAttachmentDescriptorSetPixelFormat(MTLRenderPipelineDescriptor self, nint index, MTLPixelFormat value);
        public MTLPixelFormat PixelFormat { set => WindRenderPipelineColorAttachmentDescriptorSetPixelFormat(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPipelineColorAttachmentDescriptorSetWriteMask(MTLRenderPipelineDescriptor self, nint index, MTLColorWriteMask value);
        public MTLColorWriteMask WriteMask { set => WindRenderPipelineColorAttachmentDescriptorSetWriteMask(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPipelineColorAttachmentDescriptorSetBlendingEnabled(MTLRenderPipelineDescriptor self, nint index, int value);
        public bool BlendingEnabled { set => WindRenderPipelineColorAttachmentDescriptorSetBlendingEnabled(owner, index, value ? 1 : 0); }
        [DllImport("__Internal")]
        private static extern void WindRenderPipelineColorAttachmentDescriptorSetRgbBlendOperation(MTLRenderPipelineDescriptor self, nint index, MTLBlendOperation value);
        public MTLBlendOperation RgbBlendOperation { set => WindRenderPipelineColorAttachmentDescriptorSetRgbBlendOperation(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPipelineColorAttachmentDescriptorSetAlphaBlendOperation(MTLRenderPipelineDescriptor self, nint index, MTLBlendOperation value);
        public MTLBlendOperation AlphaBlendOperation { set => WindRenderPipelineColorAttachmentDescriptorSetAlphaBlendOperation(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPipelineColorAttachmentDescriptorSetSourceRgbBlendFactor(MTLRenderPipelineDescriptor self, nint index, MTLBlendFactor value);
        public MTLBlendFactor SourceRgbBlendFactor { set => WindRenderPipelineColorAttachmentDescriptorSetSourceRgbBlendFactor(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPipelineColorAttachmentDescriptorSetDestinationRgbBlendFactor(MTLRenderPipelineDescriptor self, nint index, MTLBlendFactor value);
        public MTLBlendFactor DestinationRgbBlendFactor { set => WindRenderPipelineColorAttachmentDescriptorSetDestinationRgbBlendFactor(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPipelineColorAttachmentDescriptorSetSourceAlphaBlendFactor(MTLRenderPipelineDescriptor self, nint index, MTLBlendFactor value);
        public MTLBlendFactor SourceAlphaBlendFactor { set => WindRenderPipelineColorAttachmentDescriptorSetSourceAlphaBlendFactor(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPipelineColorAttachmentDescriptorSetDestinationAlphaBlendFactor(MTLRenderPipelineDescriptor self, nint index, MTLBlendFactor value);
        public MTLBlendFactor DestinationAlphaBlendFactor { set => WindRenderPipelineColorAttachmentDescriptorSetDestinationAlphaBlendFactor(owner, index, value); }
    }

    internal sealed class MTLRenderPassDescriptor() : MetalHandle(WindNewMTLRenderPassDescriptor())
    {
        [DllImport("__Internal")]
        private static extern nint WindNewMTLRenderPassDescriptor();
        public MetalArray<MTLRenderPassColorAttachmentDescriptor> ColorAttachments => new(index => new(this, index));
        public MetalDepthAttachment DepthAttachment => new(this, 0);
        public static MTLRenderPassDescriptor CreateRenderPassDescriptor() => new();
    }

    internal sealed class MTLRenderPassColorAttachmentDescriptor(MTLRenderPassDescriptor owner, nint index)
    {
        [DllImport("__Internal")]
        private static extern void WindRenderPassColorAttachmentDescriptorSetLoadAction(MTLRenderPassDescriptor self, nint index, MTLLoadAction value);
        public MTLLoadAction LoadAction { set => WindRenderPassColorAttachmentDescriptorSetLoadAction(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPassColorAttachmentDescriptorSetStoreAction(MTLRenderPassDescriptor self, nint index, MTLStoreAction value);
        public MTLStoreAction StoreAction { set => WindRenderPassColorAttachmentDescriptorSetStoreAction(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPassColorAttachmentDescriptorSetClearColor(MTLRenderPassDescriptor self, nint index, MTLClearColor value);
        public MTLClearColor ClearColor { set => WindRenderPassColorAttachmentDescriptorSetClearColor(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPassColorAttachmentDescriptorSetResolveTexture(MTLRenderPassDescriptor self, nint index, IMTLTexture value);
        public IMTLTexture ResolveTexture { set => WindRenderPassColorAttachmentDescriptorSetResolveTexture(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindRenderPassColorAttachmentDescriptorSetTexture(MTLRenderPassDescriptor self, nint index, IMTLTexture value);
        public IMTLTexture? Texture
        {
            get => field;
            set
            {
                field = value;
                if (value != null)
                {
                    WindRenderPassColorAttachmentDescriptorSetTexture(owner, index, value);
                }
            }
        }
    }

    internal sealed class MetalDepthAttachment(MTLRenderPassDescriptor owner, nint index)
    {
        [DllImport("__Internal")]
        private static extern void WindMetalDepthAttachmentSetLoadAction(MTLRenderPassDescriptor self, nint index, MTLLoadAction value);
        public MTLLoadAction LoadAction { set => WindMetalDepthAttachmentSetLoadAction(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindMetalDepthAttachmentSetStoreAction(MTLRenderPassDescriptor self, nint index, MTLStoreAction value);
        public MTLStoreAction StoreAction { set => WindMetalDepthAttachmentSetStoreAction(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindMetalDepthAttachmentSetClearDepth(MTLRenderPassDescriptor self, nint index, double value);
        public double ClearDepth { set => WindMetalDepthAttachmentSetClearDepth(owner, index, value); }
        [DllImport("__Internal")]
        private static extern void WindMetalDepthAttachmentSetTexture(MTLRenderPassDescriptor self, nint index, IMTLTexture value);
        public IMTLTexture Texture { set => WindMetalDepthAttachmentSetTexture(owner, index, value); }
    }
}
