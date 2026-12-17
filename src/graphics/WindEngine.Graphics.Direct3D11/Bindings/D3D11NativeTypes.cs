using WindEngine.Graphics.Direct3D11.Interop;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Direct3D11.Bindings
{
    internal enum Format
    {
        FormatUnknown = 0,
        FormatR32G32B32A32Float = 2,
        FormatR32G32B32Float = 6,
        FormatR16G16B16A16Uint = 12,
        FormatR32G32Float = 16,
        FormatR8G8B8A8Unorm = 28,
        FormatD32Float = 40,
        FormatD16Unorm = 55,
        FormatR32Uint = 42,
        FormatR16Uint = 57,
        FormatBC1Unorm = 71,
        FormatBC2Unorm = 74,
        FormatBC3Unorm = 77,
        FormatB5G6R5Unorm = 85,
        FormatB5G5R5A1Unorm = 86,
        FormatB8G8R8A8Unorm = 87,
        FormatBC6HUf16 = 95,
        FormatBC6HSf16 = 96,
        FormatBC4Unorm = 80,
        FormatBC5Unorm = 83,
        FormatBC7Unorm = 98,
        FormatB4G4R4A4Unorm = 115
    }

    internal enum ModeScanlineOrder
    {
        Unspecified = 0
    }

    internal enum ModeScaling
    {
        Unspecified = 0
    }

    internal enum SwapEffect
    {
        Discard = 0,
        FlipSequential = 3
    }

    internal enum D3DDriverType
    {
        Hardware = 1,
        Warp = 5
    }

    internal enum D3DFeatureLevel
    {
        Level91 = 0x9100,
        Level92 = 0x9200,
        Level93 = 0x9300,
        Level100 = 0xA000,
        Level101 = 0xA100,
        Level110 = 0xB000
    }

    [Flags]
    internal enum FormatSupport : uint
    {
        Texture2D = 0x20,
        ShaderSample = 0x200,
        Mip = 0x1000,
        MultisampleResolve = 0x40000
    }

    internal enum D3DPrimitiveTopology
    {
        D3DPrimitiveTopologyUndefined = 0,
        D3DPrimitiveTopologyPointlist = 1,
        D3DPrimitiveTopologyLinelist = 2,
        D3DPrimitiveTopologyLinestrip = 3,
        D3DPrimitiveTopologyTrianglelist = 4
    }

    internal enum Map
    {
        Read = 1,
        Write = 2,
        ReadWrite = 3,
        WriteDiscard = 4,
        WriteNoOverwrite = 5
    }

    internal enum Usage
    {
        Default = 0,
        Immutable = 1,
        Dynamic = 2,
        Staging = 3
    }

    [Flags]
    internal enum BindFlag : uint
    {
        None = 0,
        VertexBuffer = 0x1,
        IndexBuffer = 0x2,
        ConstantBuffer = 0x4,
        ShaderResource = 0x8,
        RenderTarget = 0x20,
        DepthStencil = 0x40,
        UnorderedAccess = 0x80
    }

    [Flags]
    internal enum CpuAccessFlag : uint
    {
        Write = 0x10000,
        Read = 0x20000
    }

    internal enum InputClassification
    {
        PerVertexData = 0,
        PerInstanceData = 1
    }

    internal enum Blend
    {
        Zero = 1,
        One = 2,
        SrcColor = 3,
        InvSrcColor = 4,
        SrcAlpha = 5,
        InvSrcAlpha = 6,
        DestAlpha = 7,
        DestColor = 9
    }

    internal enum BlendOp
    {
        Add = 1
    }

    [Flags]
    internal enum ColorWriteEnable : byte
    {
        All = 0x0F
    }

    internal enum FillMode
    {
        Wireframe = 2,
        Solid = 3
    }

    internal enum CullMode
    {
        None = 1
    }

    internal enum Filter
    {
        MinMagMipLinear = 0x15
    }

    internal enum TextureAddressMode
    {
        Wrap = 1,
        Clamp = 3
    }

    internal enum ComparisonFunc
    {
        Never = 1,
        Always = 8
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rational
    {
        public uint Numerator;
        public uint Denominator;
        public Rational(uint numerator, uint denominator)
        {
            Numerator = numerator;
            Denominator = denominator;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ModeDesc
    {
        public uint Width;
        public uint Height;
        public Rational RefreshRate;
        public Format Format;
        public ModeScanlineOrder ScanlineOrdering;
        public ModeScaling Scaling;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SampleDesc
    {
        public uint Count;
        public uint Quality;
        public SampleDesc(uint count, uint quality)
        {
            Count = count;
            Quality = quality;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SwapChainDesc
    {
        public ModeDesc BufferDesc;
        public SampleDesc SampleDesc;
        public uint BufferUsage;
        public uint BufferCount;
        public IntPtr OutputWindow;
        public Bool32 Windowed;
        public SwapEffect SwapEffect;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BufferDesc
    {
        public uint ByteWidth;
        public Usage Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
        public uint StructureByteStride;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Texture2DDesc
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public Format Format;
        public SampleDesc SampleDesc;
        public Usage Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SubresourceData
    {
        public void* PSysMem;
        public uint SysMemPitch;
        public uint SysMemSlicePitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct MappedSubresource
    {
        public void* PData;
        public uint RowPitch;
        public uint DepthPitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Box
    {
        public uint Left;
        public uint Top;
        public uint Front;
        public uint Right;
        public uint Bottom;
        public uint Back;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct InputElementDesc
    {
        public byte* SemanticName;
        public uint SemanticIndex;
        public Format Format;
        public uint InputSlot;
        public uint AlignedByteOffset;
        public InputClassification InputSlotClass;
        public uint InstanceDataStepRate;
        public InputElementDesc(byte* semanticName, uint semanticIndex, Format format, uint inputSlot, uint alignedByteOffset, InputClassification inputSlotClass, uint instanceDataStepRate)
        {
            SemanticName = semanticName;
            SemanticIndex = semanticIndex;
            Format = format;
            InputSlot = inputSlot;
            AlignedByteOffset = alignedByteOffset;
            InputSlotClass = inputSlotClass;
            InstanceDataStepRate = instanceDataStepRate;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RenderTargetBlendDesc
    {
        public Bool32 BlendEnable;
        public Blend SrcBlend;
        public Blend DestBlend;
        public BlendOp BlendOp;
        public Blend SrcBlendAlpha;
        public Blend DestBlendAlpha;
        public BlendOp BlendOpAlpha;
        public byte RenderTargetWriteMask;
    }

    [InlineArray(8)]
    internal struct RenderTargetBlendDescBuffer
    {
        private RenderTargetBlendDesc element;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BlendDesc
    {
        public Bool32 AlphaToCoverageEnable;
        public Bool32 IndependentBlendEnable;
        public RenderTargetBlendDescBuffer RenderTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RasterizerDesc
    {
        public FillMode FillMode;
        public CullMode CullMode;
        public Bool32 FrontCounterClockwise;
        public int DepthBias;
        public float DepthBiasClamp;
        public float SlopeScaledDepthBias;
        public Bool32 DepthClipEnable;
        public Bool32 ScissorEnable;
        public Bool32 MultisampleEnable;
        public Bool32 AntialiasedLineEnable;
    }

    [InlineArray(4)]
    internal struct FloatBuffer4
    {
        private float element;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SamplerDesc
    {
        public Filter Filter;
        public TextureAddressMode AddressU;
        public TextureAddressMode AddressV;
        public TextureAddressMode AddressW;
        public float MipLODBias;
        public uint MaxAnisotropy;
        public ComparisonFunc ComparisonFunc;
        public FloatBuffer4 BorderColor;
        public float MinLOD;
        public float MaxLOD;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Viewport
    {
        public float TopLeftX;
        public float TopLeftY;
        public float Width;
        public float Height;
        public float MinDepth;
        public float MaxDepth;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ShaderResourceViewDesc
    {
        public Format Format;
        public uint ViewDimension;
        public uint FirstElement;
        public uint NumElements;
        private uint unionPadding0;
        private uint unionPadding1;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct UnorderedAccessViewDesc
    {
        public Format Format;
        public uint ViewDimension;
        public uint FirstElement;
        public uint NumElements;
        public uint Flags;
    }

    internal struct ID3D11UnorderedAccessView { }
    internal struct ID3D11ComputeShader { }

    internal struct RenderTargetViewDesc
    {
    }

    internal struct ID3D11ClassInstance
    {
    }

    internal struct ID3D11DepthStencilState { }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DepthStencilDescription
    {
        public int DepthEnable, DepthWriteMask, DepthFunction, StencilEnable;
        public byte StencilReadMask, StencilWriteMask;
        public StencilFace Front, Back;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct StencilFace
    {
        public int Fail, DepthFail, Pass, Function;
    }

    internal struct ID3D11DepthStencilView
    {
    }

    internal struct ID3D11ClassLinkage
    {
    }

    internal struct ID3D11Device
    {
    }

    internal struct ID3D11DeviceContext
    {
    }

    internal struct ID3D11Buffer
    {
    }

    internal struct ID3D11Texture2D
    {
        public static readonly Guid Guid = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    }

    internal struct ID3D11RenderTargetView
    {
    }

    internal struct ID3D11ShaderResourceView
    {
    }

    internal struct ID3D11VertexShader
    {
    }

    internal struct ID3D11PixelShader
    {
    }

    internal struct ID3D11InputLayout
    {
    }

    internal struct ID3D11BlendState
    {
    }

    internal struct ID3D11RasterizerState
    {
    }

    internal struct ID3D11SamplerState
    {
    }

    internal struct IDXGISwapChain
    {
    }
}
