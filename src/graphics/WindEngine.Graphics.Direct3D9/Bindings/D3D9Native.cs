using WindEngine.Graphics.Direct3D9.Interop;
using System;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Direct3D9.Bindings
{
    internal enum Format
    {
        Unknown = 0,
        A8R8G8B8 = 21,
        A8B8G8R8 = 32,
        R5G6B5 = 23,
        A1R5G5B5 = 25,
        A4R4G4B4 = 26,
        Dxt1 = 827611204,
        Dxt3 = 861165636,
        Dxt5 = 894720068,
        Ati1 = D3DLegacyTexture.Ati1,
        Ati2 = D3DLegacyTexture.Ati2,
        D24S8 = 75,
        D16 = 80,
        Index16 = 101,
        Index32 = 102
    }

    internal enum MultisampleType
    {
        MultisampleNone = 0,
        Multisample4 = 4
    }

    internal enum Swapeffect
    {
        Discard = 1
    }

    internal enum Devtype
    {
        Hal = 1
    }

    internal enum BackbufferType
    {
        Mono = 0
    }

    internal enum Renderstatetype
    {
    }

    internal enum Texturestagestatetype
    {
    }

    internal enum Samplerstatetype
    {
    }

    internal enum Primitivetype
    {
    }

    internal enum NativePool
    {
        Default = 0,
        Managed = 1,
        SystemMemory = 2
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativePresentParameters
    {
        public uint BackBufferWidth;
        public uint BackBufferHeight;
        public Format BackBufferFormat;
        public uint BackBufferCount;
        public MultisampleType MultiSampleType;
        public uint MultiSampleQuality;
        public Swapeffect SwapEffect;
        public IntPtr HDeviceWindow;
        public Bool32 Windowed;
        public Bool32 EnableAutoDepthStencil;
        public Format AutoDepthStencilFormat;
        public uint Flags;
        public uint FullScreenRefreshRateInHz;
        public uint PresentationInterval;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect
    {
        public int X1;
        public int Y1;
        public int X2;
        public int Y2;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeViewport
    {
        public uint X;
        public uint Y;
        public uint Width;
        public uint Height;
        public float MinZ;
        public float MaxZ;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct LockedRect
    {
        public int Pitch;
        public void* PBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Vertexelement9
    {
        public ushort Stream;
        public ushort Offset;
        public byte Type;
        public byte Method;
        public byte Usage;
        public byte UsageIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Vshadercaps20
    {
        public uint Caps;
        public int DynamicFlowControlDepth;
        public int NumTemps;
        public int StaticFlowControlDepth;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Pshadercaps20
    {
        public uint Caps;
        public int DynamicFlowControlDepth;
        public int NumTemps;
        public int StaticFlowControlDepth;
        public int NumInstructionSlots;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Caps9
    {
        public Devtype DeviceType;
        public uint AdapterOrdinal;
        public uint Caps;
        public uint Caps2;
        public uint Caps3;
        public uint PresentationIntervals;
        public uint CursorCaps;
        public uint DevCaps;
        public uint PrimitiveMiscCaps;
        public uint RasterCaps;
        public uint ZCmpCaps;
        public uint SrcBlendCaps;
        public uint DestBlendCaps;
        public uint AlphaCmpCaps;
        public uint ShadeCaps;
        public uint TextureCaps;
        public uint TextureFilterCaps;
        public uint CubeTextureFilterCaps;
        public uint VolumeTextureFilterCaps;
        public uint TextureAddressCaps;
        public uint VolumeTextureAddressCaps;
        public uint LineCaps;
        public uint MaxTextureWidth;
        public uint MaxTextureHeight;
        public uint MaxVolumeExtent;
        public uint MaxTextureRepeat;
        public uint MaxTextureAspectRatio;
        public uint MaxAnisotropy;
        public float MaxVertexW;
        public float GuardBandLeft;
        public float GuardBandTop;
        public float GuardBandRight;
        public float GuardBandBottom;
        public float ExtentsAdjust;
        public uint StencilCaps;
        public uint FVFCaps;
        public uint TextureOpCaps;
        public uint MaxTextureBlendStages;
        public uint MaxSimultaneousTextures;
        public uint VertexProcessingCaps;
        public uint MaxActiveLights;
        public uint MaxUserClipPlanes;
        public uint MaxVertexBlendMatrices;
        public uint MaxVertexBlendMatrixIndex;
        public float MaxPointSize;
        public uint MaxPrimitiveCount;
        public uint MaxVertexIndex;
        public uint MaxStreams;
        public uint MaxStreamStride;
        public uint VertexShaderVersion;
        public uint MaxVertexShaderConst;
        public uint PixelShaderVersion;
        public float PixelShader1xMaxValue;
        public uint DevCaps2;
        public float MaxNpatchTessellationLevel;
        public uint Reserved5;
        public uint MasterAdapterOrdinal;
        public uint AdapterOrdinalInGroup;
        public uint NumberOfAdaptersInGroup;
        public uint DeclTypes;
        public uint NumSimultaneousRTs;
        public uint StretchRectFilterCaps;
        public Vshadercaps20 VS20Caps;
        public Pshadercaps20 PS20Caps;
        public uint VertexTextureFilterCaps;
        public uint MaxVShaderInstructionsExecuted;
        public uint MaxPShaderInstructionsExecuted;
        public uint MaxVertexShader30InstructionSlots;
        public uint MaxPixelShader30InstructionSlots;
    }

    internal struct RGNData
    {
    }

    internal struct IDirect3D9
    {
    }

    internal struct IDirect3DDevice9
    {
    }

    internal struct IDirect3DSwapChain9
    {
    }

    internal struct IDirect3DBaseTexture9
    {
    }

    internal struct IDirect3DTexture9
    {
    }

    internal struct IDirect3DVertexBuffer9
    {
    }

    internal struct IDirect3DIndexBuffer9
    {
    }

    internal struct IDirect3DSurface9
    {
    }

    internal struct IDirect3DPixelShader9
    {
    }

    internal struct IDirect3DVertexShader9
    {
    }

    internal struct IDirect3DVertexDeclaration9
    {
    }

    internal static unsafe class D3D9NativeLibrary
    {
        private const string LibraryName = "d3d9.dll";
        private const string CreateExportName = "Direct3DCreate9";
        private static readonly object syncRoot = new();
        private static IntPtr library;
        private static IntPtr createDirect3D9;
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

        public static delegate* unmanaged[Stdcall]<uint, IDirect3D9*> GetCreateDirect3D9()
        {
            EnsureLoaded();
            return (delegate* unmanaged[Stdcall]<uint, IDirect3D9*>)createDirect3D9;
        }

        private static void EnsureLoaded()
        {
            if (!TryLoad(out string error))
            {
                throw new DllNotFoundException(error);
            }
        }

        private static void Load()
        {
            if (!NativeLibrary.TryLoad(LibraryName, out IntPtr loadedLibrary))
            {
                loadError = $"{LibraryName} is not available";
                loadAttempted = true;
                return;
            }

            if (!NativeLibrary.TryGetExport(loadedLibrary, CreateExportName, out IntPtr loadedExport))
            {
                NativeLibrary.Free(loadedLibrary);
                loadError = $"{LibraryName} does not expose {CreateExportName}";
                loadAttempted = true;
                return;
            }

            library = loadedLibrary;
            createDirect3D9 = loadedExport;
            // The export is cached for the process lifetime; unloading here would invalidate it.
            loadAttempted = true;
        }
    }
}
