namespace WindEngine.Graphics.Metal;

public enum MetalPlatform { MacOS, IOS, TvOS, MacCatalyst, VisionOS }

// Values from the Metal framework headers. Metal deployment requires a 64-bit process.
internal enum MTLPixelFormat
{
    Invalid = 0, B5G6R5Unorm = 40, A1BGR5Unorm = 41, ABGR4Unorm = 42,
    RGBA8Unorm = 70, BGRA8Unorm = 80, PVRTC_RGB_2BPP = 160, PVRTC_RGB_4BPP = 162,
    PVRTC_RGBA_2BPP = 164, PVRTC_RGBA_4BPP = 166, EAC_R11Unorm = 170, EAC_RG11Unorm = 174,
    EAC_RGBA8 = 178, ETC2_RGB8 = 180, ETC2_RGB8A1 = 182, Depth32Float = 252
}
internal enum MTLTextureType { k2D = 2, k2DMultisample = 4 }
internal enum MTLStorageMode { Shared, Managed, Private }
[Flags] internal enum MTLTextureUsage { ShaderRead = 1, ShaderWrite = 2, RenderTarget = 4 }
[Flags] internal enum MTLResourceOptions { StorageModeShared = 0, CpuCacheModeWriteCombined = 1, StorageModePrivate = 32 }
internal enum MTLPrimitiveType { Line = 1, Triangle = 3 }
internal enum MTLIndexType { UInt16, UInt32 }
internal enum MTLVertexFormat { UChar4Normalized = 9, UShort4 = 15, Float2 = 29, Float3 = 30, Float4 = 31 }
internal enum MTLVertexStepFunction { PerVertex = 1 }
internal enum MTLCompareFunction { Less = 1 }
internal enum MTLLoadAction { Load = 1, Clear = 2 }
internal enum MTLStoreAction { Store = 1, StoreAndMultisampleResolve = 3 }
internal enum MTLBlendFactor { One = 1, OneMinusSourceColor = 3, SourceAlpha, OneMinusSourceAlpha, DestinationColor, DestinationAlpha = 8 }
internal enum MTLColorWriteMask { All = 15 }
internal enum MTLBlendOperation { Add }
internal enum MTLSamplerMinMagFilter { Linear = 1 }
internal enum MTLSamplerMipFilter { Linear = 2 }
internal enum MTLSamplerAddressMode { ClampToEdge = 0, Repeat = 2 }
internal enum MTLCommandBufferStatus { Completed = 4, Error = 5 }
internal readonly record struct MTLSize(nint Width, nint Height, nint Depth);
internal readonly record struct MTLOrigin(nint X, nint Y, nint Z);
internal readonly record struct MTLRegion(MTLOrigin Origin, MTLSize Size);
internal readonly record struct MTLClearColor(double Red, double Green, double Blue, double Alpha);
internal readonly record struct MTLViewport(double X, double Y, double Width, double Height, double Near, double Far);
internal record struct MTLScissorRect(nuint X, nuint Y, nuint Width, nuint Height);
