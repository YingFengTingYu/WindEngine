using static WindEngine.Graphics.Metal.ObjC;

namespace WindEngine.Graphics.Metal;

internal sealed class MTLCompileOptions() : MetalObject(New("MTLCompileOptions"))
{
    internal bool CanSelectLanguage => Has(Handle, "setLanguageVersion:");
    internal uint LanguageVersion
    {
        get => CanSelectLanguage ? (uint)Get("languageVersion") : 1u << 16;
        set { if (CanSelectLanguage) Set("setLanguageVersion:", (nint)value); }
    }
}

internal sealed class MTLTextureDescriptor() : MetalObject(New("MTLTextureDescriptor"))
{
    internal static MTLTextureDescriptor CreateTexture2DDescriptor(MTLPixelFormat format, nuint width, nuint height, bool mipmapped)
    {
        var texture = new MTLTextureDescriptor();
        texture.TextureType = MTLTextureType.k2D;
        texture.Set("setPixelFormat:", (nint)format);
        texture.Set("setWidth:", (nint)width);
        texture.Set("setHeight:", (nint)height);
        return texture;
    }

    internal MTLTextureType TextureType { set => Set("setTextureType:", (nint)value); }
    internal nuint SampleCount { set => Set("setSampleCount:", (nint)value); }
    internal nuint MipmapLevelCount { set => Set("setMipmapLevelCount:", (nint)value); }
    internal MTLStorageMode StorageMode { set { if (Has(Handle, "setStorageMode:")) Set("setStorageMode:", (nint)value); } }
    internal MTLTextureUsage Usage
    {
        get => (MTLTextureUsage)Get("usage");
        set { if (Has(Handle, "setUsage:")) Set("setUsage:", (nint)value); }
    }
}

internal sealed class MTLDepthStencilDescriptor() : MetalObject(New("MTLDepthStencilDescriptor"))
{
    internal MTLCompareFunction DepthCompareFunction { set => Set("setDepthCompareFunction:", (nint)value); }
    internal bool DepthWriteEnabled { set => Set("setDepthWriteEnabled:", value); }
}

internal sealed class MTLSamplerDescriptor() : MetalObject(New("MTLSamplerDescriptor"))
{
    internal MTLSamplerMinMagFilter MinFilter { set => Set("setMinFilter:", (nint)value); }
    internal MTLSamplerMinMagFilter MagFilter { set => Set("setMagFilter:", (nint)value); }
    internal MTLSamplerMipFilter MipFilter { set => Set("setMipFilter:", (nint)value); }
    internal MTLSamplerAddressMode SAddressMode { set => Set("setSAddressMode:", (nint)value); }
    internal MTLSamplerAddressMode TAddressMode { set => Set("setTAddressMode:", (nint)value); }
    internal bool NormalizedCoordinates { set => Set("setNormalizedCoordinates:", value); }
}

internal sealed class MTLVertexDescriptor() : MetalObject(New("MTLVertexDescriptor"))
{
    internal VertexArray Attributes => new(Get("attributes"));
    internal VertexArray Layouts => new(Get("layouts"));

    internal readonly struct VertexArray(nint array)
    {
        internal VertexEntry this[nint index] => new(Send(array, Sel("objectAtIndexedSubscript:"), index));
    }

    internal sealed class VertexEntry(nint obj)
    {
        internal MTLVertexFormat Format { set => Send(obj, Sel("setFormat:"), (nint)value); }
        internal nuint Offset { set => Send(obj, Sel("setOffset:"), (nint)value); }
        internal nuint BufferIndex { set => Send(obj, Sel("setBufferIndex:"), (nint)value); }
        internal nuint Stride { set => Send(obj, Sel("setStride:"), (nint)value); }
        internal MTLVertexStepFunction StepFunction { set => Send(obj, Sel("setStepFunction:"), (nint)value); }
    }
}

internal sealed class MTLRenderPipelineDescriptor() : MetalObject(New("MTLRenderPipelineDescriptor"))
{
    internal MetalFunction VertexFunction { set => Set("setVertexFunction:", value.Handle); }
    internal MetalFunction FragmentFunction { set => Set("setFragmentFunction:", value.Handle); }
    internal MTLVertexDescriptor VertexDescriptor { set => Set("setVertexDescriptor:", value.Handle); }
    internal MTLPixelFormat DepthAttachmentPixelFormat { set => Set("setDepthAttachmentPixelFormat:", (nint)value); }
    internal nuint RasterSampleCount { set => Set(Has(Handle, "setRasterSampleCount:") ? "setRasterSampleCount:" : "setSampleCount:", (nint)value); }
    internal ColorArray ColorAttachments => new(Get("colorAttachments"));
    internal readonly struct ColorArray(nint array)
    {
        internal MTLRenderPipelineColorAttachmentDescriptor this[int index] => new(Send(array, Sel("objectAtIndexedSubscript:"), index));
    }
}

internal readonly struct MTLRenderPipelineColorAttachmentDescriptor(nint obj)
{
    internal MTLPixelFormat PixelFormat { set => Send(obj, Sel("setPixelFormat:"), (nint)value); }
    internal MTLColorWriteMask WriteMask { set => Send(obj, Sel("setWriteMask:"), (nint)value); }
    internal bool BlendingEnabled { set => SetBool(obj, Sel("setBlendingEnabled:"), value ? (byte)1 : (byte)0); }
    internal MTLBlendOperation RgbBlendOperation { set => Send(obj, Sel("setRgbBlendOperation:"), (nint)value); }
    internal MTLBlendOperation AlphaBlendOperation { set => Send(obj, Sel("setAlphaBlendOperation:"), (nint)value); }
    internal MTLBlendFactor SourceRgbBlendFactor { set => Send(obj, Sel("setSourceRGBBlendFactor:"), (nint)value); }
    internal MTLBlendFactor DestinationRgbBlendFactor { set => Send(obj, Sel("setDestinationRGBBlendFactor:"), (nint)value); }
    internal MTLBlendFactor SourceAlphaBlendFactor { set => Send(obj, Sel("setSourceAlphaBlendFactor:"), (nint)value); }
    internal MTLBlendFactor DestinationAlphaBlendFactor { set => Send(obj, Sel("setDestinationAlphaBlendFactor:"), (nint)value); }
}

internal sealed class MTLRenderPassDescriptor(bool modern) : MetalObject(New(modern ? "MTL4RenderPassDescriptor" : "MTLRenderPassDescriptor"))
{
    internal ColorArray ColorAttachments => new(Get("colorAttachments"));
    internal MTLRenderPassColorAttachmentDescriptor DepthAttachment => new(Get("depthAttachment"));
    internal readonly struct ColorArray(nint array)
    {
        internal MTLRenderPassColorAttachmentDescriptor this[int index] => new(Send(array, Sel("objectAtIndexedSubscript:"), index));
    }
}

internal sealed class MTLRenderPassColorAttachmentDescriptor(nint obj)
{
    internal MetalNativeTexture? Texture { get; set { field = value; Send(obj, Sel("setTexture:"), value?.Handle ?? 0); } }
    internal MetalNativeTexture? ResolveTexture { set => Send(obj, Sel("setResolveTexture:"), value?.Handle ?? 0); }
    internal MTLLoadAction LoadAction { set => Send(obj, Sel("setLoadAction:"), (nint)value); }
    internal MTLStoreAction StoreAction { set => Send(obj, Sel("setStoreAction:"), (nint)value); }
    internal MTLClearColor ClearColor { set => SetColor(obj, Sel("setClearColor:"), value); }
    internal double ClearDepth { set => SetDouble(obj, Sel("setClearDepth:"), value); }
}
