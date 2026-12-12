using WindEngine.Graphics.Direct3D12.Interop;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Direct3D12.Bindings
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
        FormatR32Uint = 42,
        FormatR16Uint = 57,
        FormatBC1Unorm = 71,
        FormatBC2Unorm = 74,
        FormatBC3Unorm = 77,
        FormatBC6HUf16 = 95,
        FormatBC6HSf16 = 96,
        FormatBC4Unorm = 80,
        FormatBC5Unorm = 83,
        FormatBC7Unorm = 98,
        FormatB5G6R5Unorm = 85,
        FormatB5G5R5A1Unorm = 86,
        FormatB8G8R8A8Unorm = 87,
        FormatB4G4R4A4Unorm = 115
    }

    internal enum D3DFeatureLevel
    {
        Level110 = 0xB000
    }

    internal enum CommandListType
    {
        Direct = 0
    }

    internal enum CommandQueueFlags
    {
        None = 0
    }

    internal enum DescriptorHeapType
    {
        CbvSrvUav = 0,
        Rtv = 2,
        Dsv = 3
    }

    [Flags]
    internal enum DescriptorHeapFlags
    {
        None = 0,
        ShaderVisible = 1
    }

    internal enum FenceFlags
    {
        None = 0
    }

    internal enum GpuPreference
    {
        HighPerformance = 2
    }

    [Flags]
    internal enum AdapterFlag : uint
    {
        None = 0,
        Software = 2
    }

    internal enum Feature
    {
        PresentAllowTearing = 0
    }

    internal enum Scaling
    {
        Stretch = 0
    }

    internal enum SwapEffect
    {
        FlipSequential = 3,
        FlipDiscard = 4
    }

    internal enum AlphaMode
    {
        Unspecified = 0,
        Ignore = 3
    }

    [Flags]
    internal enum SwapChainFlag : uint
    {
        None = 0,
        AllowTearing = 0x800
    }

    internal enum D3DRootSignatureVersion
    {
        Version1 = 1
    }

    internal enum DescriptorRangeType
    {
        Srv = 0,
        Uav = 1
    }

    internal enum RootParameterType
    {
        TypeDescriptorTable = 0,
        Type32BitConstants = 1,
        TypeCbv = 2,
        TypeSrv = 3,
        TypeUav = 4
    }

    internal enum ShaderVisibility
    {
        All = 0,
        Vertex = 1,
        Pixel = 5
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
        Less = 2,
        Always = 8
    }

    internal enum StaticBorderColor
    {
        TransparentBlack = 0
    }

    [Flags]
    internal enum RootSignatureFlags
    {
        None = 0,
        AllowInputAssemblerInputLayout = 1,
        DenyHullShaderRootAccess = 4,
        DenyDomainShaderRootAccess = 8,
        DenyGeometryShaderRootAccess = 0x10
    }

    internal enum Blend
    {
        One = 2,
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

    internal enum LogicOp
    {
        Noop = 4
    }

    [Flags]
    internal enum ColorWriteEnable : byte
    {
        All = 0x0F
    }

    internal enum FillMode
    {
        Solid = 3
    }

    internal enum CullMode
    {
        None = 1
    }

    internal enum ConservativeRasterizationMode
    {
        Off = 0
    }

    internal enum DepthWriteMask
    {
        Zero = 0,
        All = 1
    }

    internal enum StencilOp
    {
        Keep = 1
    }

    internal enum InputClassification
    {
        PerVertexData = 0
    }

    internal enum IndexBufferStripCutValue
    {
        ValueDisabled = 0
    }

    internal enum PrimitiveTopologyType
    {
        Line = 2,
        Triangle = 3
    }

    internal enum PipelineStateFlags
    {
        None = 0
    }

    internal enum HeapType
    {
        Default = 1,
        Upload = 2,
        Readback = 3
    }

    internal enum CpuPageProperty
    {
        Unknown = 0
    }

    internal enum MemoryPool
    {
        Unknown = 0
    }

    internal enum HeapFlags
    {
        None = 0
    }

    internal enum ResourceDimension
    {
        Buffer = 1,
        Texture2D = 3
    }

    internal enum TextureLayout
    {
        LayoutUnknown = 0,
        LayoutRowMajor = 1
    }

    [Flags]
    internal enum ResourceFlags
    {
        None = 0,
        AllowRenderTarget = 1,
        AllowDepthStencil = 2,
        AllowUnorderedAccess = 4
    }

    [Flags]
    internal enum ResourceStates : uint
    {
        Common = 0,
        Present = 0,
        VertexAndConstantBuffer = 1,
        IndexBuffer = 2,
        RenderTarget = 4,
        UnorderedAccess = 8,
        DepthWrite = 0x10,
        NonPixelShaderResource = 0x40,
        PixelShaderResource = 0x80,
        IndirectArgument = 0x200,
        CopyDest = 0x400,
        CopySource = 0x800,
        ResolveDest = 0x1000,
        ResolveSource = 0x2000,
        GenericRead = VertexAndConstantBuffer | IndexBuffer | NonPixelShaderResource | PixelShaderResource | IndirectArgument | CopySource
    }

    internal enum SrvDimension
    {
        Texture2D = 4
    }

    internal enum TextureCopyType
    {
        SubresourceIndex = 0,
        PlacedFootprint = 1
    }

    internal enum ResourceBarrierType
    {
        Transition = 0,
        UnorderedAccess = 2
    }

    internal enum ResourceBarrierFlags
    {
        None = 0
    }

    internal enum D3DPrimitiveTopology
    {
        D3DPrimitiveTopologyLinelist = 2,
        D3DPrimitiveTopologyTrianglelist = 4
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
    internal struct CommandQueueDesc
    {
        public CommandListType Type;
        public int Priority;
        public CommandQueueFlags Flags;
        public uint NodeMask;
        public CommandQueueDesc(CommandListType type)
        {
            Type = type;
            Priority = 0;
            Flags = CommandQueueFlags.None;
            NodeMask = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DescriptorHeapDesc
    {
        public DescriptorHeapType Type;
        public uint NumDescriptors;
        public DescriptorHeapFlags Flags;
        public uint NodeMask;
        public DescriptorHeapDesc(DescriptorHeapType type, uint numDescriptors, DescriptorHeapFlags flags = DescriptorHeapFlags.None, uint nodeMask = 0)
        {
            Type = type;
            NumDescriptors = numDescriptors;
            Flags = flags;
            NodeMask = nodeMask;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CpuDescriptorHandle
    {
        public nuint Ptr;
        public CpuDescriptorHandle(nuint ptr)
        {
            Ptr = ptr;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GpuDescriptorHandle
    {
        public ulong Ptr;
        public GpuDescriptorHandle(ulong ptr)
        {
            Ptr = ptr;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct ShaderBytecode
    {
        public void* PShaderBytecode;
        public nuint BytecodeLength;
        public ShaderBytecode(void* shaderBytecode, nuint bytecodeLength)
        {
            PShaderBytecode = shaderBytecode;
            BytecodeLength = bytecodeLength;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DescriptorRange
    {
        public DescriptorRangeType RangeType;
        public uint NumDescriptors;
        public uint BaseShaderRegister;
        public uint RegisterSpace;
        public uint OffsetInDescriptorsFromTableStart;
        public DescriptorRange(DescriptorRangeType rangeType, uint numDescriptors, uint baseShaderRegister, uint registerSpace, uint offset)
        {
            RangeType = rangeType;
            NumDescriptors = numDescriptors;
            BaseShaderRegister = baseShaderRegister;
            RegisterSpace = registerSpace;
            OffsetInDescriptorsFromTableStart = offset;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct RootDescriptorTable
    {
        public uint NumDescriptorRanges;
        public DescriptorRange* PDescriptorRanges;
        public RootDescriptorTable(uint numDescriptorRanges, DescriptorRange* descriptorRanges)
        {
            NumDescriptorRanges = numDescriptorRanges;
            PDescriptorRanges = descriptorRanges;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RootConstants
    {
        public uint ShaderRegister;
        public uint RegisterSpace;
        public uint Num32BitValues;
        public RootConstants(uint shaderRegister, uint registerSpace, uint num32BitValues)
        {
            ShaderRegister = shaderRegister;
            RegisterSpace = registerSpace;
            Num32BitValues = num32BitValues;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RootDescriptor
    {
        public uint ShaderRegister;
        public uint RegisterSpace;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct RootParameterUnion
    {
        [FieldOffset(0)]
        public RootDescriptorTable DescriptorTable;
        [FieldOffset(0)]
        public RootConstants Constants;
        [FieldOffset(0)]
        public RootDescriptor Descriptor;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RootParameter
    {
        public RootParameterType ParameterType;
        public RootParameterUnion Anonymous;
        public ShaderVisibility ShaderVisibility;
        public ref RootDescriptorTable DescriptorTable => ref MemoryMarshal.CreateSpan(ref Anonymous, 1)[0].DescriptorTable;
        public ref RootConstants Constants => ref MemoryMarshal.CreateSpan(ref Anonymous, 1)[0].Constants;
        public ref RootDescriptor Descriptor => ref MemoryMarshal.CreateSpan(ref Anonymous, 1)[0].Descriptor;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct StaticSamplerDesc
    {
        public Filter Filter;
        public TextureAddressMode AddressU;
        public TextureAddressMode AddressV;
        public TextureAddressMode AddressW;
        public float MipLODBias;
        public uint MaxAnisotropy;
        public ComparisonFunc ComparisonFunc;
        public StaticBorderColor BorderColor;
        public float MinLOD;
        public float MaxLOD;
        public uint ShaderRegister;
        public uint RegisterSpace;
        public ShaderVisibility ShaderVisibility;
        public StaticSamplerDesc(Filter filter, TextureAddressMode addressU, TextureAddressMode addressV, TextureAddressMode addressW, float mipLodBias, uint maxAnisotropy, ComparisonFunc comparisonFunc, StaticBorderColor borderColor, float minLod, float maxLod, uint shaderRegister, uint registerSpace, ShaderVisibility shaderVisibility)
        {
            Filter = filter;
            AddressU = addressU;
            AddressV = addressV;
            AddressW = addressW;
            MipLODBias = mipLodBias;
            MaxAnisotropy = maxAnisotropy;
            ComparisonFunc = comparisonFunc;
            BorderColor = borderColor;
            MinLOD = minLod;
            MaxLOD = maxLod;
            ShaderRegister = shaderRegister;
            RegisterSpace = registerSpace;
            ShaderVisibility = shaderVisibility;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct RootSignatureDesc
    {
        public uint NumParameters;
        public RootParameter* PParameters;
        public uint NumStaticSamplers;
        public StaticSamplerDesc* PStaticSamplers;
        public RootSignatureFlags Flags;
        public RootSignatureDesc(uint numParameters, RootParameter* parameters, uint numStaticSamplers, StaticSamplerDesc* staticSamplers, RootSignatureFlags flags)
        {
            NumParameters = numParameters;
            PParameters = parameters;
            NumStaticSamplers = numStaticSamplers;
            PStaticSamplers = staticSamplers;
            Flags = flags;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RenderTargetBlendDesc
    {
        public Bool32 BlendEnable;
        public Bool32 LogicOpEnable;
        public Blend SrcBlend;
        public Blend DestBlend;
        public BlendOp BlendOp;
        public Blend SrcBlendAlpha;
        public Blend DestBlendAlpha;
        public BlendOp BlendOpAlpha;
        public LogicOp LogicOp;
        public byte RenderTargetWriteMask;
        public RenderTargetBlendDesc(bool blendEnable, bool logicOpEnable, Blend srcBlend, Blend destBlend, BlendOp blendOp, Blend srcBlendAlpha, Blend destBlendAlpha, BlendOp blendOpAlpha, LogicOp logicOp, byte renderTargetWriteMask)
        {
            BlendEnable = blendEnable;
            LogicOpEnable = logicOpEnable;
            SrcBlend = srcBlend;
            DestBlend = destBlend;
            BlendOp = blendOp;
            SrcBlendAlpha = srcBlendAlpha;
            DestBlendAlpha = destBlendAlpha;
            BlendOpAlpha = blendOpAlpha;
            LogicOp = logicOp;
            RenderTargetWriteMask = renderTargetWriteMask;
        }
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
        public BlendDesc(bool alphaToCoverageEnable, bool independentBlendEnable)
        {
            this = default;
            AlphaToCoverageEnable = alphaToCoverageEnable;
            IndependentBlendEnable = independentBlendEnable;
        }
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
        public Bool32 MultisampleEnable;
        public Bool32 AntialiasedLineEnable;
        public uint ForcedSampleCount;
        public ConservativeRasterizationMode ConservativeRaster;
        public RasterizerDesc(FillMode fillMode, CullMode cullMode, bool frontCounterClockwise, int depthBias, float depthBiasClamp, float slopeScaledDepthBias, bool depthClipEnable, bool multisampleEnable, bool antialiasedLineEnable, uint forcedSampleCount, ConservativeRasterizationMode conservativeRaster)
        {
            FillMode = fillMode;
            CullMode = cullMode;
            FrontCounterClockwise = frontCounterClockwise;
            DepthBias = depthBias;
            DepthBiasClamp = depthBiasClamp;
            SlopeScaledDepthBias = slopeScaledDepthBias;
            DepthClipEnable = depthClipEnable;
            MultisampleEnable = multisampleEnable;
            AntialiasedLineEnable = antialiasedLineEnable;
            ForcedSampleCount = forcedSampleCount;
            ConservativeRaster = conservativeRaster;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DepthStencilopDesc
    {
        public StencilOp StencilFailOp;
        public StencilOp StencilDepthFailOp;
        public StencilOp StencilPassOp;
        public ComparisonFunc StencilFunc;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DepthStencilDesc
    {
        public Bool32 DepthEnable;
        public DepthWriteMask DepthWriteMask;
        public ComparisonFunc DepthFunc;
        public Bool32 StencilEnable;
        public byte StencilReadMask;
        public byte StencilWriteMask;
        public DepthStencilopDesc FrontFace;
        public DepthStencilopDesc BackFace;
        public DepthStencilDesc(bool depthEnable, DepthWriteMask depthWriteMask, ComparisonFunc depthFunc, bool stencilEnable, byte stencilReadMask, byte stencilWriteMask)
        {
            DepthEnable = depthEnable;
            DepthWriteMask = depthWriteMask;
            DepthFunc = depthFunc;
            StencilEnable = stencilEnable;
            StencilReadMask = stencilReadMask;
            StencilWriteMask = stencilWriteMask;
            FrontFace = new DepthStencilopDesc
            {
                StencilFailOp = StencilOp.Keep,
                StencilDepthFailOp = StencilOp.Keep,
                StencilPassOp = StencilOp.Keep,
                StencilFunc = ComparisonFunc.Always
            };
            BackFace = FrontFace;
        }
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
    internal unsafe struct InputLayoutDesc
    {
        public InputElementDesc* PInputElementDescs;
        public uint NumElements;
        public InputLayoutDesc(InputElementDesc* inputElements, uint numElements)
        {
            PInputElementDescs = inputElements;
            NumElements = numElements;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct StreamOutputDesc
    {
        public void* PSODeclaration;
        public uint NumEntries;
        public uint* PBufferStrides;
        public uint NumStrides;
        public uint RasterizedStream;
    }

    [InlineArray(8)]
    internal struct FormatBuffer
    {
        private Format element;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct CachedPipelineState
    {
        public void* PCachedBlob;
        public nuint CachedBlobSizeInBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct ComputePipelineStateDesc
    {
        public ID3D12RootSignature* RootSignature;
        public ShaderBytecode Shader;
        public uint NodeMask;
        public CachedPipelineState CachedState;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct GraphicsPipelineStateDesc
    {
        public ID3D12RootSignature* PRootSignature;
        public ShaderBytecode VS;
        public ShaderBytecode PS;
        public ShaderBytecode DS;
        public ShaderBytecode HS;
        public ShaderBytecode GS;
        public StreamOutputDesc StreamOutput;
        public BlendDesc BlendState;
        public uint SampleMask;
        public RasterizerDesc RasterizerState;
        public DepthStencilDesc DepthStencilState;
        public InputLayoutDesc InputLayout;
        public IndexBufferStripCutValue IBStripCutValue;
        public PrimitiveTopologyType PrimitiveTopologyType;
        public uint NumRenderTargets;
        public FormatBuffer RTVFormats;
        public Format DSVFormat;
        public SampleDesc SampleDesc;
        public uint NodeMask;
        public CachedPipelineState CachedPSO;
        public PipelineStateFlags Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HeapProperties
    {
        public HeapType Type;
        public CpuPageProperty CPUPageProperty;
        public MemoryPool MemoryPoolPreference;
        public uint CreationNodeMask;
        public uint VisibleNodeMask;
        public HeapProperties(HeapType type)
        {
            Type = type;
            CPUPageProperty = CpuPageProperty.Unknown;
            MemoryPoolPreference = MemoryPool.Unknown;
            CreationNodeMask = 1;
            VisibleNodeMask = 1;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ResourceDesc
    {
        public ResourceDimension Dimension;
        public ulong Alignment;
        public ulong Width;
        public uint Height;
        public ushort DepthOrArraySize;
        public ushort MipLevels;
        public Format Format;
        public SampleDesc SampleDesc;
        public TextureLayout Layout;
        public ResourceFlags Flags;
        public ResourceDesc(ResourceDimension dimension, ulong alignment, ulong width, uint height, ushort depthOrArraySize, ushort mipLevels, Format format, SampleDesc sampleDesc, TextureLayout layout, ResourceFlags flags)
        {
            Dimension = dimension;
            Alignment = alignment;
            Width = width;
            Height = height;
            DepthOrArraySize = depthOrArraySize;
            MipLevels = mipLevels;
            Format = format;
            SampleDesc = sampleDesc;
            Layout = layout;
            Flags = flags;
        }
    }

    [InlineArray(4)]
    internal struct Float4
    {
        private float element;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DepthStencilValue
    {
        public float Depth;
        public byte Stencil;
    }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    internal struct ClearValueUnion
    {
        [FieldOffset(0)]
        public Float4 Color;
        [FieldOffset(0)]
        public DepthStencilValue DepthStencil;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ClearValue
    {
        public Format Format;
        public ClearValueUnion Anonymous;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VertexBufferView
    {
        public ulong BufferLocation;
        public uint SizeInBytes;
        public uint StrideInBytes;
        public VertexBufferView(ulong bufferLocation, uint sizeInBytes, uint strideInBytes)
        {
            BufferLocation = bufferLocation;
            SizeInBytes = sizeInBytes;
            StrideInBytes = strideInBytes;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct IndexBufferView
    {
        public ulong BufferLocation;
        public uint SizeInBytes;
        public Format Format;
        public IndexBufferView(ulong bufferLocation, uint sizeInBytes, Format format)
        {
            BufferLocation = bufferLocation;
            SizeInBytes = sizeInBytes;
            Format = format;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Tex2DSrv
    {
        public uint MostDetailedMip;
        public uint MipLevels;
        public uint PlaneSlice;
        public float ResourceMinLODClamp;
        public Tex2DSrv(uint mostDetailedMip, uint mipLevels, uint planeSlice, float resourceMinLodClamp)
        {
            MostDetailedMip = mostDetailedMip;
            MipLevels = mipLevels;
            PlaneSlice = planeSlice;
            ResourceMinLODClamp = resourceMinLodClamp;
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct ShaderResourceViewDescUnion
    {
        [FieldOffset(0)]
        private ulong alignment;
        [FieldOffset(0)]
        public Tex2DSrv Texture2D;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ShaderResourceViewDesc
    {
        public Format Format;
        public SrvDimension ViewDimension;
        public uint Shader4ComponentMapping;
        public ShaderResourceViewDescUnion Anonymous;
        public ref Tex2DSrv Texture2D => ref MemoryMarshal.CreateSpan(ref Anonymous, 1)[0].Texture2D;
    }

    internal struct RenderTargetViewDesc
    {
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SubresourceFootprint
    {
        public Format Format;
        public uint Width;
        public uint Height;
        public uint Depth;
        public uint RowPitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PlacedSubresourceFootprint
    {
        public ulong Offset;
        public SubresourceFootprint Footprint;
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    internal struct TextureCopyLocationUnion
    {
        [FieldOffset(0)]
        public PlacedSubresourceFootprint PlacedFootprint;
        [FieldOffset(0)]
        public uint SubresourceIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct TextureCopyLocation
    {
        public ID3D12Resource* PResource;
        public TextureCopyType Type;
        public TextureCopyLocationUnion Anonymous;
        public TextureCopyLocation(ID3D12Resource* resource, TextureCopyType type, TextureCopyLocationUnion? anonymous, PlacedSubresourceFootprint? placedFootprint, uint? subresourceIndex)
        {
            this = default;
            PResource = resource;
            Type = type;
            if (anonymous.HasValue)
            {
                Anonymous = anonymous.Value;
            }

            if (placedFootprint.HasValue)
            {
                Anonymous.PlacedFootprint = placedFootprint.Value;
            }

            if (subresourceIndex.HasValue)
            {
                Anonymous.SubresourceIndex = subresourceIndex.Value;
            }
        }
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
    internal struct Range
    {
        public nuint Begin;
        public nuint End;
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
        public Viewport(float topLeftX, float topLeftY, float width, float height, float minDepth, float maxDepth)
        {
            TopLeftX = topLeftX;
            TopLeftY = topLeftY;
            Width = width;
            Height = height;
            MinDepth = minDepth;
            MaxDepth = maxDepth;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct ResourceTransitionBarrier
    {
        public ID3D12Resource* PResource;
        public uint Subresource;
        public ResourceStates StateBefore;
        public ResourceStates StateAfter;
        public ResourceTransitionBarrier(ID3D12Resource* resource, uint subresource, ResourceStates stateBefore, ResourceStates stateAfter)
        {
            PResource = resource;
            Subresource = subresource;
            StateBefore = stateBefore;
            StateAfter = stateAfter;
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal unsafe struct ResourceBarrierUnion
    {
        [FieldOffset(0)]
        public ResourceTransitionBarrier Transition;
        [FieldOffset(0)]
        public ID3D12Resource* UnorderedAccessResource;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ResourceBarrier
    {
        public ResourceBarrierType Type;
        public ResourceBarrierFlags Flags;
        public ResourceBarrierUnion Anonymous;
        public ref ResourceTransitionBarrier Transition => ref MemoryMarshal.CreateSpan(ref Anonymous, 1)[0].Transition;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SwapChainDesc1
    {
        public uint Width;
        public uint Height;
        public Format Format;
        public Bool32 Stereo;
        public SampleDesc SampleDesc;
        public uint BufferUsage;
        public uint BufferCount;
        public Scaling Scaling;
        public SwapEffect SwapEffect;
        public AlphaMode AlphaMode;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rational
    {
        public uint Numerator;
        public uint Denominator;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SwapChainFullscreenDesc
    {
        public Rational RefreshRate;
        public int ScanlineOrdering;
        public int Scaling;
        public Bool32 Windowed;
    }

    [InlineArray(128)]
    internal struct Char128
    {
        private char element;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct AdapterDesc1
    {
        public Char128 Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public Luid AdapterLuid;
        public uint Flags;
    }

    internal struct IUnknown
    {
    }

    internal struct ID3D10Blob
    {
    }

    internal unsafe struct IDXGIFactory1
    {
        public static readonly Guid Guid = new("770aae78-f26f-4dba-a829-253c83d1b387");
    }

    internal unsafe struct IDXGIFactory2
    {
        public static readonly Guid Guid = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
    }

    internal unsafe struct IDXGIFactory4
    {
        public static readonly Guid Guid = new("1bc6ea02-ef36-464f-bf0c-21ca39e5168a");
    }

    internal unsafe struct IDXGIFactory5
    {
        public static readonly Guid Guid = new("7632e1f5-ee65-4dca-87fd-84cd75f8838d");
    }

    internal unsafe struct IDXGIFactory6
    {
        public static readonly Guid Guid = new("c1b6694f-ff09-44a9-b03c-77900a0a1d17");
    }

    internal unsafe struct IDXGIAdapter1
    {
        public static readonly Guid Guid = new("29038f61-3839-4626-91fd-086879011a05");
    }

    internal unsafe struct IDXGIOutput
    {
        public static readonly Guid Guid = new("ae02eedb-c735-4690-8d52-5a8dc20213aa");
    }

    internal unsafe struct IDXGISwapChain1
    {
        public static readonly Guid Guid = new("790a45f7-0d42-4876-983a-0a55cfe6f4aa");
    }

    internal unsafe struct IDXGISwapChain3
    {
        public static readonly Guid Guid = new("94d99bdb-f1f8-4ab0-b236-7da0170edab1");
    }

    internal unsafe struct ID3D12Device
    {
        public static readonly Guid Guid = new("189819f1-1db6-4b57-be54-1821339b85f7");
    }

    internal unsafe struct ID3D12CommandQueue
    {
        public static readonly Guid Guid = new("0ec870a6-5d7e-4c22-8cfc-5baae07616ed");
    }

    internal unsafe struct ID3D12CommandAllocator
    {
        public static readonly Guid Guid = new("6102dee4-af59-4b09-b999-b44d73f09b24");
    }

    internal unsafe struct ID3D12GraphicsCommandList
    {
        public static readonly Guid Guid = new("5b160d0f-ac1b-4185-8ba8-b3ae42a5a455");
    }

    internal unsafe struct ID3D12Fence
    {
        public static readonly Guid Guid = new("0a753dcf-c4d8-4b91-adf6-be5a60d95a76");
    }

    internal unsafe struct ID3D12DescriptorHeap
    {
        public static readonly Guid Guid = new("8efb471d-616c-4f49-90f7-127bb763fa51");
    }

    internal unsafe struct ID3D12RootSignature
    {
        public static readonly Guid Guid = new("c54a6b66-72df-4ee8-8be5-a946a1429214");
    }

    internal unsafe struct ID3D12PipelineState
    {
        public static readonly Guid Guid = new("765a30f3-f624-4c6f-a828-ace948622445");
    }

    internal unsafe struct ID3D12Resource
    {
        public static readonly Guid Guid = new("696442be-a72e-4059-bc79-5b5c98040fad");
    }

    internal static class NativeGuids
    {
        public static Guid Get<T>()
            where T : unmanaged
        {
            Type type = typeof(T);
            if (type == typeof(IDXGIFactory1))
            {
                return IDXGIFactory1.Guid;
            }

            if (type == typeof(IDXGIFactory2))
            {
                return IDXGIFactory2.Guid;
            }

            if (type == typeof(IDXGIFactory4))
            {
                return IDXGIFactory4.Guid;
            }

            if (type == typeof(IDXGIFactory5))
            {
                return IDXGIFactory5.Guid;
            }

            if (type == typeof(IDXGIFactory6))
            {
                return IDXGIFactory6.Guid;
            }

            if (type == typeof(IDXGIAdapter1))
            {
                return IDXGIAdapter1.Guid;
            }

            if (type == typeof(IDXGIOutput))
            {
                return IDXGIOutput.Guid;
            }

            if (type == typeof(IDXGISwapChain1))
            {
                return IDXGISwapChain1.Guid;
            }

            if (type == typeof(IDXGISwapChain3))
            {
                return IDXGISwapChain3.Guid;
            }

            if (type == typeof(ID3D12Device))
            {
                return ID3D12Device.Guid;
            }

            if (type == typeof(ID3D12CommandQueue))
            {
                return ID3D12CommandQueue.Guid;
            }

            if (type == typeof(ID3D12CommandAllocator))
            {
                return ID3D12CommandAllocator.Guid;
            }

            if (type == typeof(ID3D12GraphicsCommandList))
            {
                return ID3D12GraphicsCommandList.Guid;
            }

            if (type == typeof(ID3D12Fence))
            {
                return ID3D12Fence.Guid;
            }

            if (type == typeof(ID3D12DescriptorHeap))
            {
                return ID3D12DescriptorHeap.Guid;
            }

            if (type == typeof(ID3D12RootSignature))
            {
                return ID3D12RootSignature.Guid;
            }

            if (type == typeof(ID3D12PipelineState))
            {
                return ID3D12PipelineState.Guid;
            }

            if (type == typeof(ID3D12Resource))
            {
                return ID3D12Resource.Guid;
            }

            throw new NotSupportedException($"No native interface GUID is registered for {type.FullName}.");
        }
    }
}
