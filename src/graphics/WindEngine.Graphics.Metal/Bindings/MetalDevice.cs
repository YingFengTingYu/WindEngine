using System.Runtime.InteropServices;
using static WindEngine.Graphics.Metal.ObjC;

namespace WindEngine.Graphics.Metal;

internal sealed unsafe class MetalDevice(nint handle, MetalPlatform platform, bool simulator) : MetalObject(objc_retain(handle))
{
    // Resolve lazily so referencing the package does not require Metal to exist at load time.
    private static readonly Lazy<nint> createDevice = new(() =>
        NativeLibrary.TryLoad("/System/Library/Frameworks/Metal.framework/Metal", out nint library) &&
        NativeLibrary.TryGetExport(library, "MTLCreateSystemDefaultDevice", out nint symbol) ? symbol : 0);

    internal static nint CreateSystemDefault()
    {
        if (!Environment.Is64BitProcess || createDevice.Value == 0)
            throw new PlatformNotSupportedException("The Metal framework is unavailable.");
        nint device = ((delegate* unmanaged<nint>)createDevice.Value)();
        return device != 0 ? device : throw new NotSupportedException("This device does not support Metal.");
    }

    internal MetalPlatform Platform => platform;
    internal bool IsMac => platform is MetalPlatform.MacOS or MetalPlatform.MacCatalyst;
    internal bool IsSimulator => simulator;
    internal bool HasSelector(string name) => Has(Handle, name);
    internal bool Flag(string name) => HasSelector(name) && Bool(Handle, Sel(name)) != 0;
    internal bool Supports(string query, nint value) => HasSelector(query) && Bool(Handle, Sel(query), value) != 0;
    internal bool UnifiedMemory { get; } = Has(handle, "hasUnifiedMemory") && Bool(handle, Sel("hasUnifiedMemory")) != 0;
    internal nint RecommendedMaxWorkingSetSize => HasSelector("recommendedMaxWorkingSetSize") ? Get("recommendedMaxWorkingSetSize") : 0;
    internal nint CurrentAllocatedSize => HasSelector("currentAllocatedSize") ? Get("currentAllocatedSize") : 0;
    internal MTLSize MaxThreadsPerThreadgroup => Size(Handle, "maxThreadsPerThreadgroup");

    internal MetalCommandQueue CreateCommandQueue(bool modern) => new(this, modern);
    internal MetalBuffer? CreateBuffer(nuint size, MTLResourceOptions options)
    {
        nint obj = Send(Handle, Sel("newBufferWithLength:options:"), (nint)size, (nint)options);
        return obj == 0 ? null : new(obj);
    }

    internal MetalNativeTexture? CreateTexture(MTLTextureDescriptor desc)
    {
        nint obj = Send(Handle, Sel("newTextureWithDescriptor:"), desc.Handle);
        return obj == 0 ? null : new(obj);
    }

    internal MetalLibrary? CreateLibrary(string source, MTLCompileOptions options, out NSError? error)
    {
        nint err = 0;
        nint obj = Send(Handle, Sel("newLibraryWithSource:options:error:"), String(source), options.Handle, (nint)(&err));
        error = ObjC.Error(err);
        return obj == 0 ? null : new(obj);
    }

    internal MetalRenderPipelineState? CreateRenderPipelineState(MTLRenderPipelineDescriptor desc, out NSError? error)
    {
        nint err = 0;
        nint obj = Send(Handle, Sel("newRenderPipelineStateWithDescriptor:error:"), desc.Handle, (nint)(&err));
        error = ObjC.Error(err);
        return obj == 0 ? null : new(obj);
    }

    internal MetalComputePipelineState? CreateComputePipelineState(MetalFunction function, out NSError? error)
    {
        nint err = 0;
        nint obj = Send(Handle, Sel("newComputePipelineStateWithFunction:error:"), function.Handle, (nint)(&err));
        error = ObjC.Error(err);
        return obj == 0 ? null : new(obj);
    }

    internal MetalSamplerState CreateSamplerState(MTLSamplerDescriptor desc) => new(Send(Handle, Sel("newSamplerStateWithDescriptor:"), desc.Handle));
    internal MetalDepthStencilState CreateDepthStencilState(MTLDepthStencilDescriptor desc) => new(Send(Handle, Sel("newDepthStencilStateWithDescriptor:"), desc.Handle));
}

internal sealed class MetalDrawable(nint obj) : MetalObject(obj)
{
    internal static MetalDrawable? Acquire(nint view, bool layer)
    {
        nint drawable = Send(view, Sel(layer ? "nextDrawable" : "currentDrawable"));
        return drawable == 0 ? null : new(objc_retain(drawable));
    }
    internal MetalNativeTexture Texture => new(objc_retain(Get("texture")));
}

internal sealed class MetalNativeTexture(nint obj) : MetalObject(obj)
{
    internal nuint Width => (nuint)Get("width");
    internal nuint Height => (nuint)Get("height");
    internal void ReplaceRegion(MTLRegion region, nuint mip, nint bytes, nuint pitch) =>
        Replace(Handle, Sel("replaceRegion:mipmapLevel:withBytes:bytesPerRow:"), region, mip, bytes, pitch);
}

internal sealed class MetalBuffer(nint obj) : MetalObject(obj)
{
    internal nint Contents => Get("contents");
    internal nuint Length => (nuint)Get("length");
    internal nint Address => Get("gpuAddress");
}

internal sealed class MetalLibrary(nint obj) : MetalObject(obj)
{
    internal MetalFunction? CreateFunction(string name)
    {
        nint function = Send(Handle, Sel("newFunctionWithName:"), String(name));
        return function == 0 ? null : new(function);
    }
}

internal sealed class MetalFunction(nint obj) : MetalObject(obj);
internal sealed class MetalRenderPipelineState(nint obj) : MetalObject(obj);
internal sealed class MetalDepthStencilState(nint obj) : MetalObject(obj);
internal sealed class MetalSamplerState(nint obj) : MetalObject(obj);
internal sealed class MetalComputePipelineState(nint obj) : MetalObject(obj)
{
    internal nuint MaxTotalThreadsPerThreadgroup => (nuint)Get("maxTotalThreadsPerThreadgroup");
}
