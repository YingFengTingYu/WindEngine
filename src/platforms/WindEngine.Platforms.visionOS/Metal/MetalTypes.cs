using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Metal
{
    // Matches Metal.framework on arm64. The native bridge passes these by value.
    internal enum MTLPixelFormat : ulong
    {
        Invalid = 0, B5G6R5Unorm = 40, A1BGR5Unorm = 41, ABGR4Unorm = 42,
        RGBA8Unorm = 70, BGRA8Unorm = 80, PVRTC_RGB_2BPP = 160, PVRTC_RGB_4BPP = 162,
        PVRTC_RGBA_2BPP = 164, PVRTC_RGBA_4BPP = 166, EAC_R11Unorm = 170, EAC_RG11Unorm = 174,
        EAC_RGBA8 = 178, ETC2_RGB8 = 180, ETC2_RGB8A1 = 182, Depth32Float = 252
    }

    internal enum MTLStorageMode : ulong { Shared, Managed, Private }
    internal enum MTLTextureType : ulong { k2DMultisample = 4 }
    internal enum MTLTextureUsage : ulong { ShaderRead = 1, ShaderWrite = 2, RenderTarget = 4 }
    internal enum MTLResourceOptions : ulong { StorageModeShared = 0, CpuCacheModeWriteCombined = 1, StorageModePrivate = 32 }
    internal enum MTLLoadAction : ulong { Load = 1, Clear = 2 }
    internal enum MTLStoreAction : ulong { Store = 1, StoreAndMultisampleResolve = 3 }
    internal enum MTLGpuFamily : ulong { Apple3 = 1003, Mac2 = 2002 }
    internal enum MTLCommandBufferStatus : ulong { Error = 5 }
    internal enum MTLPrimitiveType : ulong { Line = 1, Triangle = 3 }
    internal enum MTLIndexType : ulong { UInt16, UInt32 }
    internal enum MTLBlendFactor : ulong
    {
        One = 1, OneMinusSourceColor = 3, SourceAlpha = 4, OneMinusSourceAlpha = 5,
        DestinationColor = 6, DestinationAlpha = 8
    }
    internal enum MTLBlendOperation : ulong { Add }
    internal enum MTLColorWriteMask : ulong { All = 15 }
    internal enum MTLCompareFunction : ulong { Less = 1 }
    internal enum MTLVertexFormat : ulong { UChar4Normalized = 9, UShort4 = 15, Float2 = 29, Float3 = 30, Float4 = 31 }
    internal enum MTLVertexStepFunction : ulong { PerVertex = 1 }
    internal enum MTLSamplerAddressMode : ulong { ClampToEdge = 0, Repeat = 2 }
    internal enum MTLSamplerMinMagFilter : ulong { Linear = 1 }
    internal enum MTLSamplerMipFilter : ulong { Linear = 2 }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct MTLSize(nint Width, nint Height, nint Depth);
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct MTLOrigin(nint X, nint Y, nint Z);
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct MTLRegion(MTLOrigin Origin, MTLSize Size);
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct MTLClearColor(double Red, double Green, double Blue, double Alpha);
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct MTLViewport(double X, double Y, double Width, double Height, double Near, double Far);
    [StructLayout(LayoutKind.Sequential)]
    internal struct MTLScissorRect
    {
        public nuint X, Y, Width, Height;
    }
}
