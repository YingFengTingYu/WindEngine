using WindEngine.Graphics.Direct3D9.Interop;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using D3D9Format = WindEngine.Graphics.Direct3D9.Bindings.Format;

namespace WindEngine.Graphics.Direct3D9.Bindings
{
    [Flags]
    internal enum VertexFormat : uint
    {
        PositionRhw = 0x004,
        Diffuse = 0x040,
        Texture1 = 0x100
    }

    [Flags]
    internal enum CreateFlags : uint
    {
        SoftwareVertexProcessing = 0x20,
        HardwareVertexProcessing = 0x40,
        Multithreaded = 0x04
    }

    [Flags]
    internal enum Usage : uint
    {
        RenderTarget = 0x1,
        WriteOnly = 0x8,
        Dynamic = 0x200
    }

    [Flags]
    internal enum ClearFlags : uint
    {
        Target = 0x1,
        ZBuffer = 0x2
    }

    [Flags]
    internal enum LockFlags : uint
    {
        None = 0,
        ReadOnly = 0x10,
        NoOverwrite = 0x1000,
        Discard = 0x2000
    }

    internal enum DeviceType : uint
    {
        Hardware = 1
    }

    internal enum Pool : uint
    {
        Default = 0,
        Managed = 1,
        SystemMemory = 2
    }

    internal enum PrimitiveType : uint
    {
        LineList = 2,
        TriangleList = 4
    }

    internal enum RenderState : uint
    {
        ZEnable = 7,
        ZWriteEnable = 14,
        AlphaTestEnable = 15,
        SourceBlend = 19,
        DestinationBlend = 20,
        CullMode = 22,
        AlphaBlendEnable = 27,
        Lighting = 137,
        BlendOperation = 171,
        ScissorTestEnable = 174,
        SeparateAlphaBlendEnable = 206,
        SourceBlendAlpha = 207,
        DestinationBlendAlpha = 208,
        BlendOperationAlpha = 209
    }

    internal enum SamplerState : uint
    {
        AddressU = 1,
        AddressV = 2,
        MagFilter = 5,
        MinFilter = 6,
        MipFilter = 7
    }

    internal enum TextureStage : uint
    {
        ColorOperation = 1,
        ColorArg1 = 2,
        ColorArg2 = 3,
        AlphaOperation = 4,
        AlphaArg1 = 5,
        AlphaArg2 = 6
    }

    internal enum TextureOperation : uint
    {
        Disable = 1,
        SelectArg2 = 3,
        Modulate = 4
    }

    internal enum TextureArgument : uint
    {
        Diffuse = 0,
        Texture = 2
    }

    internal enum Blend : uint
    {
        Zero = 1,
        One = 2,
        InverseSourceColor = 4,
        SourceAlpha = 5,
        InverseSourceAlpha = 6,
        DestinationAlpha = 7,
        DestinationColor = 9
    }

    internal enum BlendOperation : uint
    {
        Add = 1
    }

    internal enum Cull : uint
    {
        None = 1
    }

    internal enum TextureAddress : uint
    {
        Wrap = 1,
        Clamp = 3
    }

    internal enum TextureFilter : uint
    {
        None = 0,
        Point = 1,
        Linear = 2
    }

    internal enum SwapEffect : uint
    {
        Discard = 1
    }

    internal enum PresentInterval : uint
    {
        One = 1,
        Immediate = 0x80000000u
    }

    internal enum DeclarationType : byte
    {
        Float2 = 1,
        Float3 = 2,
        Float4 = 3,
        Color = 4,
        Short4 = 7,
        Unused = 17
    }

    internal enum DeclarationMethod : byte
    {
        Default = 0
    }

    internal enum DeclarationUsage : byte
    {
        Position = 0,
        BlendWeight = 1,
        BlendIndices = 2,
        Normal = 3,
        TextureCoordinate = 5,
        Color = 10
    }

    internal readonly struct RawColorBGRA
    {
        public readonly byte B;
        public readonly byte G;
        public readonly byte R;
        public readonly byte A;
        public RawColorBGRA(byte b, byte g, byte r, byte a)
        {
            this.B = b;
            this.G = g;
            this.R = r;
            this.A = a;
        }

        internal uint ToUInt32()
        {
            return (uint)(this.B | (this.G << 8) | (this.R << 16) | (this.A << 24));
        }
    }

    internal readonly struct RawRectangle
    {
        public readonly int Left;
        public readonly int Top;
        public readonly int Right;
        public readonly int Bottom;
        public RawRectangle(int left, int top, int right, int bottom)
        {
            this.Left = left;
            this.Top = top;
            this.Right = right;
            this.Bottom = bottom;
        }

        internal readonly Box2D<int> ToBox2D()
        {
            return new Box2D<int>(this.Left, this.Top, this.Right, this.Bottom);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct RawVector4
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly float W;
        public RawVector4(float x, float y, float z, float w)
        {
            this.X = x;
            this.Y = y;
            this.Z = z;
            this.W = w;
        }
    }

    internal struct RawViewport
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public float MinDepth;
        public float MaxDepth;
    }

    internal readonly struct DataRectangle
    {
        public readonly IntPtr DataPointer;
        public readonly int Pitch;
        public DataRectangle(IntPtr dataPointer, int pitch)
        {
            this.DataPointer = dataPointer;
            this.Pitch = pitch;
        }
    }

    internal sealed class PresentParameters
    {
        public int BackBufferWidth { get; set; }
        public int BackBufferHeight { get; set; }
        public D3D9Format BackBufferFormat { get; set; }
        public int BackBufferCount { get; set; }
        public IntPtr DeviceWindowHandle { get; set; }
        public bool Windowed { get; set; }
        public SwapEffect SwapEffect { get; set; }
        public PresentInterval PresentationInterval { get; set; }

        internal NativePresentParameters ToNative()
        {
            return new NativePresentParameters
            {
                BackBufferWidth = (uint)Math.Max(1, BackBufferWidth),
                BackBufferHeight = (uint)Math.Max(1, BackBufferHeight),
                BackBufferFormat = BackBufferFormat,
                BackBufferCount = (uint)Math.Max(1, BackBufferCount),
                MultiSampleType = MultisampleType.MultisampleNone,
                MultiSampleQuality = 0,
                SwapEffect = (Swapeffect)SwapEffect,
                HDeviceWindow = DeviceWindowHandle,
                Windowed = Windowed,
                EnableAutoDepthStencil = false,
                AutoDepthStencilFormat = D3D9Format.Unknown,
                Flags = 0,
                FullScreenRefreshRateInHz = 0,
                PresentationInterval = (uint)PresentationInterval
            };
        }
    }

    internal readonly record struct Capabilities(Version VertexShaderVersion, Version PixelShaderVersion);
    internal readonly struct VertexElement
    {
        private readonly ushort stream;
        private readonly ushort offset;
        private readonly DeclarationType type;
        private readonly DeclarationMethod method;
        private readonly DeclarationUsage usage;
        private readonly byte usageIndex;
        public VertexElement(short stream, short offset, DeclarationType type, DeclarationMethod method, DeclarationUsage usage, byte usageIndex)
        {
            this.stream = (ushort)stream;
            this.offset = (ushort)offset;
            this.type = type;
            this.method = method;
            this.usage = usage;
            this.usageIndex = usageIndex;
        }

        private VertexElement(ushort stream, ushort offset, DeclarationType type, DeclarationMethod method, DeclarationUsage usage, byte usageIndex)
        {
            this.stream = stream;
            this.offset = offset;
            this.type = type;
            this.method = method;
            this.usage = usage;
            this.usageIndex = usageIndex;
        }

        public static VertexElement VertexDeclarationEnd { get; } = new(0xFF, 0, DeclarationType.Unused, DeclarationMethod.Default, 0, 0);

        internal Vertexelement9 ToNative()
        {
            return new Vertexelement9
            {
                Stream = this.stream,
                Offset = this.offset,
                Type = (byte)this.type,
                Method = (byte)this.method,
                Usage = (byte)this.usage,
                UsageIndex = this.usageIndex
            };
        }
    }

    internal sealed class D3D9Exception : GraphicsDeviceException
    {
        public D3D9Exception(int hresult, string operation) : base($"{operation} failed with HRESULT 0x{hresult:X8}.")
        {
            HResult = hresult;
        }
    }

    internal unsafe sealed class Direct3D : IDisposable
    {
        private const uint D3DSdkVersion = 32;
        private ComPtr<IDirect3D9> handle;
        public Direct3D()
        {
            IDirect3D9* result = D3D9Compat.Direct3DCreate9(D3DSdkVersion);
            if (result == null)
            {
                throw new D3D9Exception(unchecked((int)0x8876086A), "Direct3DCreate9");
            }

            this.handle = default;
            this.handle.Handle = result;
        }

        internal ComPtr<IDirect3D9> Handle => this.handle;

        public void Dispose()
        {
            D3D9Compat.DisposeIfSet(this.handle);
            this.handle = default;
        }
    }

    internal unsafe sealed class Device : IDisposable
    {
        private ComPtr<IDirect3DDevice9> handle;
        private PixelShader pixelShader;
        private VertexShader vertexShader;
        private VertexDeclaration vertexDeclaration;
        public Device(Direct3D direct3D, int adapter, DeviceType deviceType, IntPtr focusWindow, CreateFlags behaviorFlags, PresentParameters presentParameters)
        {
            ArgumentNullException.ThrowIfNull(direct3D);
            ArgumentNullException.ThrowIfNull(presentParameters);
            NativePresentParameters nativePresentParameters = presentParameters.ToNative();
            D3D9Compat.Check(D3D9Compat.CreateDevice(direct3D.Handle, (uint)adapter, (Devtype)deviceType, focusWindow, (uint)behaviorFlags, ref nativePresentParameters, ref this.handle), "IDirect3D9.CreateDevice");
        }

        internal ComPtr<IDirect3DDevice9> Handle => this.handle;

        public Capabilities Capabilities
        {
            get
            {
                Caps9 caps = default;
                D3D9Compat.Check(D3D9Compat.GetDeviceCaps(this.handle, ref caps), "IDirect3DDevice9.GetDeviceCaps");
                return new Capabilities(ToVersion(caps.VertexShaderVersion), ToVersion(caps.PixelShaderVersion));
            }
        }

        public VertexFormat VertexFormat { set => D3D9Compat.Check(D3D9Compat.SetFVF(this.handle, (uint)value), "IDirect3DDevice9.SetFVF"); }

        public PixelShader PixelShader
        {
            get => this.pixelShader;
            set
            {
                D3D9Compat.Check(D3D9Compat.SetPixelShader(this.handle, value == null ? null : value.Handle.Handle), "IDirect3DDevice9.SetPixelShader");
                this.pixelShader = value;
            }
        }

        public VertexShader VertexShader
        {
            get => this.vertexShader;
            set
            {
                D3D9Compat.Check(D3D9Compat.SetVertexShader(this.handle, value == null ? null : value.Handle.Handle), "IDirect3DDevice9.SetVertexShader");
                this.vertexShader = value;
            }
        }

        public VertexDeclaration VertexDeclaration
        {
            get => this.vertexDeclaration;
            set
            {
                D3D9Compat.Check(D3D9Compat.SetVertexDeclaration(this.handle, value == null ? null : value.Handle.Handle), "IDirect3DDevice9.SetVertexDeclaration");
                this.vertexDeclaration = value;
            }
        }

        public RawViewport Viewport
        {
            set
            {
                NativeViewport viewport = new()
                {
                    X = (uint)Math.Max(0, value.X),
                    Y = (uint)Math.Max(0, value.Y),
                    Width = (uint)Math.Max(1, value.Width),
                    Height = (uint)Math.Max(1, value.Height),
                    MinZ = value.MinDepth,
                    MaxZ = value.MaxDepth
                };
                D3D9Compat.Check(D3D9Compat.SetViewport(this.handle, ref viewport), "IDirect3DDevice9.SetViewport");
            }
        }

        public RawRectangle ScissorRect
        {
            set
            {
                Box2D<int> rect = value.ToBox2D();
                D3D9Compat.Check(D3D9Compat.SetScissorRect(this.handle, ref rect), "IDirect3DDevice9.SetScissorRect");
            }
        }

        public int TestCooperativeLevel() => D3D9Compat.TestCooperativeLevel(this.handle);

        public void Reset(PresentParameters presentParameters)
        {
            ArgumentNullException.ThrowIfNull(presentParameters);
            NativePresentParameters nativePresentParameters = presentParameters.ToNative();
            D3D9Compat.Check(D3D9Compat.Reset(this.handle, ref nativePresentParameters), "IDirect3DDevice9.Reset");
        }

        public void Present()
        {
            D3D9Compat.Check(D3D9Compat.Present(this.handle, null, null, IntPtr.Zero, null), "IDirect3DDevice9.Present");
        }

        public SwapChain CreateAdditionalSwapChain(PresentParameters presentParameters)
        {
            ArgumentNullException.ThrowIfNull(presentParameters);
            NativePresentParameters nativePresentParameters = presentParameters.ToNative();
            ComPtr<IDirect3DSwapChain9> swapChain = default;
            D3D9Compat.Check(D3D9Compat.CreateAdditionalSwapChain(this.handle, ref nativePresentParameters, ref swapChain), "IDirect3DDevice9.CreateAdditionalSwapChain");
            return new SwapChain(swapChain);
        }

        public void BeginScene()
        {
            D3D9Compat.Check(D3D9Compat.BeginScene(this.handle), "IDirect3DDevice9.BeginScene");
        }

        public void EndScene()
        {
            D3D9Compat.Check(D3D9Compat.EndScene(this.handle), "IDirect3DDevice9.EndScene");
        }

        public void Clear(ClearFlags flags, RawColorBGRA color, float z, int stencil)
        {
            D3D9Compat.Check(D3D9Compat.Clear(this.handle, 0, null, (uint)flags, color.ToUInt32(), z, (uint)stencil), "IDirect3DDevice9.Clear");
        }

        public Texture CreateTexture(int width, int height, int levels, Usage usage, D3D9Format format, Pool pool)
        {
            ComPtr<IDirect3DTexture9> texture = default;
            D3D9Compat.Check(D3D9Compat.CreateTexture(this.handle, (uint)Math.Max(1, width), (uint)Math.Max(1, height), (uint)Math.Max(1, levels), (uint)usage, format, (NativePool)pool, ref texture, null), "IDirect3DDevice9.CreateTexture");
            return new Texture(texture);
        }

        public VertexBuffer CreateVertexBuffer(int length, Usage usage, Pool pool)
        {
            ComPtr<IDirect3DVertexBuffer9> vertexBuffer = default;
            D3D9Compat.Check(D3D9Compat.CreateVertexBuffer(this.handle, (uint)Math.Max(1, length), (uint)usage, 0, (NativePool)pool, ref vertexBuffer, null), "IDirect3DDevice9.CreateVertexBuffer");
            return new VertexBuffer(vertexBuffer);
        }

        public IndexBuffer CreateIndexBuffer(int length, Usage usage, D3D9Format format, Pool pool)
        {
            ComPtr<IDirect3DIndexBuffer9> indexBuffer = default;
            D3D9Compat.Check(D3D9Compat.CreateIndexBuffer(this.handle, (uint)Math.Max(1, length), (uint)usage, format, (NativePool)pool, ref indexBuffer, null), "IDirect3DDevice9.CreateIndexBuffer");
            return new IndexBuffer(indexBuffer);
        }

        public Surface CreateOffscreenPlainSurface(int width, int height, D3D9Format format, Pool pool)
        {
            ComPtr<IDirect3DSurface9> surface = default;
            D3D9Compat.Check(D3D9Compat.CreateOffscreenPlainSurface(this.handle, (uint)Math.Max(1, width), (uint)Math.Max(1, height), format, (NativePool)pool, ref surface, null), "IDirect3DDevice9.CreateOffscreenPlainSurface");
            return new Surface(surface);
        }

        public Surface GetBackBuffer(int swapChain, int backBuffer)
        {
            ComPtr<IDirect3DSurface9> surface = default;
            D3D9Compat.Check(D3D9Compat.GetBackBuffer(this.handle, (uint)swapChain, (uint)backBuffer, BackbufferType.Mono, ref surface), "IDirect3DDevice9.GetBackBuffer");
            return new Surface(surface);
        }

        public Surface CreateDepthSurface(int width, int height, MultisampleType samples = MultisampleType.MultisampleNone)
        {
            ComPtr<IDirect3DSurface9> surface = D3D9Compat.CreateDepthSurface(handle, (uint)width, (uint)height, samples);
            return new Surface(surface);
        }

        public Surface CreateMultisampleColor(int width, int height, D3D9Format format)
        {
            IDirect3DSurface9* surface = null;
            var create = (delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, uint, D3D9Format, MultisampleType, uint, int, IDirect3DSurface9**, void*, int>)D3D9Compat.GetVTable(this.handle)[28];
            D3D9Compat.Check(create(this.handle.Handle, (uint)width, (uint)height, format, MultisampleType.Multisample4, 0, 0, &surface, null),
                "IDirect3DDevice9.CreateRenderTarget");
            return new Surface(new() { Handle = surface });
        }

        public void ResolveColor(Surface source, Surface destination)
        {
            var stretch = (delegate* unmanaged[Stdcall]<IDirect3DDevice9*, IDirect3DSurface9*, void*, IDirect3DSurface9*, void*, uint, int>)D3D9Compat.GetVTable(this.handle)[34];
            D3D9Compat.Check(stretch(this.handle.Handle, source.Handle.Handle, null, destination.Handle.Handle, null, 0),
                "IDirect3DDevice9.StretchRect");
        }

        public void SetDepthSurface(Surface surface) =>
            D3D9Compat.Check(D3D9Compat.SetDepthSurface(handle, surface == null ? null : surface.Handle.Handle), "IDirect3DDevice9.SetDepthStencilSurface");

        public void SetRenderTarget(int renderTargetIndex, Surface surface)
        {
            if (renderTargetIndex == 0) ArgumentNullException.ThrowIfNull(surface);
            D3D9Compat.Check(D3D9Compat.SetRenderTarget(this.handle, (uint)renderTargetIndex, surface == null ? null : surface.Handle.Handle), "IDirect3DDevice9.SetRenderTarget");
        }

        public void GetRenderTargetData(Surface renderTarget, Surface destination)
        {
            ArgumentNullException.ThrowIfNull(renderTarget);
            ArgumentNullException.ThrowIfNull(destination);
            D3D9Compat.Check(D3D9Compat.GetRenderTargetData(this.handle, renderTarget.Handle.Handle, destination.Handle.Handle), "IDirect3DDevice9.GetRenderTargetData");
        }

        public void UpdateSurface(Surface source, Surface destination)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(destination);
            D3D9Compat.Check(D3D9Compat.UpdateSurface(this.handle, source.Handle.Handle, (Box2D<int>*)null, destination.Handle.Handle, (Vector2D<int>*)null), "IDirect3DDevice9.UpdateSurface");
        }

        public void UpdateSurface(Surface source, Surface destination, int destinationX, int destinationY)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(destination);
            Vector2D<int> destinationPoint = new(destinationX, destinationY);
            D3D9Compat.Check(D3D9Compat.UpdateSurface(this.handle, source.Handle.Handle, (Box2D<int>*)null, destination.Handle.Handle, &destinationPoint), "IDirect3DDevice9.UpdateSurface");
        }

        public void SetTexture(int stage, Texture texture)
        {
            IDirect3DBaseTexture9* nativeTexture = texture == null ? null : (IDirect3DBaseTexture9*)texture.Handle.Handle;
            D3D9Compat.Check(D3D9Compat.SetTexture(this.handle, (uint)stage, nativeTexture), "IDirect3DDevice9.SetTexture");
        }

        public void SetRenderState(RenderState state, bool value)
        {
            SetRenderState(state, value ? 1u : 0u);
        }

        public void SetRenderState(RenderState state, Blend value)
        {
            SetRenderState(state, (uint)value);
        }

        public void SetRenderState(RenderState state, BlendOperation value)
        {
            SetRenderState(state, (uint)value);
        }

        public void SetRenderState(RenderState state, Cull value)
        {
            SetRenderState(state, (uint)value);
        }

        public void SetTextureStageState(int stage, TextureStage state, TextureOperation value)
        {
            SetTextureStageState(stage, state, (uint)value);
        }

        public void SetTextureStageState(int stage, TextureStage state, TextureArgument value)
        {
            SetTextureStageState(stage, state, (uint)value);
        }

        public void SetSamplerState(int stage, SamplerState state, TextureAddress value)
        {
            SetSamplerState(stage, state, (uint)value);
        }

        public void SetSamplerState(int stage, SamplerState state, TextureFilter value)
        {
            SetSamplerState(stage, state, (uint)value);
        }

        public void SetVertexShaderConstant(int startRegister, ReadOnlySpan<RawVector4> data)
        {
            if (data.IsEmpty)
            {
                return;
            }

            fixed (RawVector4* dataPointer = data)
            {
                D3D9Compat.Check(D3D9Compat.SetVertexShaderConstantF(this.handle, (uint)startRegister, (float*)dataPointer, (uint)data.Length), "IDirect3DDevice9.SetVertexShaderConstantF");
            }
        }

        public void SetPixelShaderConstant(int startRegister, ReadOnlySpan<RawVector4> data)
        {
            if (data.IsEmpty)
            {
                return;
            }

            fixed (RawVector4* dataPointer = data)
            {
                D3D9Compat.Check(D3D9Compat.SetPixelShaderConstantF(this.handle, (uint)startRegister, (float*)dataPointer, (uint)data.Length), "IDirect3DDevice9.SetPixelShaderConstantF");
            }
        }

        public void DrawUserPrimitives<T>(PrimitiveType primitiveType, int primitiveCount, T[] vertices, int first = 0)
            where T : unmanaged
        {
            if (primitiveCount <= 0 || vertices == null || vertices.Length == 0)
            {
                return;
            }

            fixed (T* data = &vertices[first])
            {
                D3D9Compat.Check(D3D9Compat.DrawPrimitiveUP(this.handle, (Primitivetype)primitiveType, (uint)primitiveCount, data, (uint)Unsafe.SizeOf<T>()), "IDirect3DDevice9.DrawPrimitiveUP");
            }
        }

        public void SetStreamFrequency(int stream, uint frequency) =>
            D3D9Compat.Check(D3D9Compat.SetStreamFrequency(handle, (uint)stream, frequency), "IDirect3DDevice9.SetStreamSourceFreq");

        public void SetStreamSource(int stream, VertexBuffer vertexBuffer, int offsetBytes, int stride)
        {
            D3D9Compat.Check(D3D9Compat.SetStreamSource(this.handle, (uint)stream, vertexBuffer == null ? null : vertexBuffer.Handle.Handle, (uint)Math.Max(0, offsetBytes), vertexBuffer == null ? 0u : (uint)Math.Max(1, stride)), "IDirect3DDevice9.SetStreamSource");
        }

        public void DrawPrimitives(PrimitiveType primitiveType, int startVertex, int primitiveCount)
        {
            if (primitiveCount <= 0)
            {
                return;
            }

            D3D9Compat.Check(D3D9Compat.DrawPrimitive(this.handle, (Primitivetype)primitiveType, (uint)Math.Max(0, startVertex), (uint)primitiveCount), "IDirect3DDevice9.DrawPrimitive");
        }

        public void SetIndices(IndexBuffer indexBuffer)
        {
            D3D9Compat.Check(D3D9Compat.SetIndices(this.handle, indexBuffer == null ? null : indexBuffer.Handle.Handle), "IDirect3DDevice9.SetIndices");
        }

        public void DrawIndexedPrimitives(PrimitiveType primitiveType, int baseVertexIndex, int minimumVertexIndex, int vertexCount, int startIndex, int primitiveCount)
        {
            if (primitiveCount <= 0)
            {
                return;
            }

            D3D9Compat.Check(D3D9Compat.DrawIndexedPrimitive(this.handle, (Primitivetype)primitiveType, baseVertexIndex, (uint)Math.Max(0, minimumVertexIndex), (uint)Math.Max(0, vertexCount), (uint)Math.Max(0, startIndex), (uint)primitiveCount), "IDirect3DDevice9.DrawIndexedPrimitive");
        }

        internal PixelShader CreatePixelShader(ShaderBytecode bytecode)
        {
            ArgumentNullException.ThrowIfNull(bytecode);
            fixed (byte* shaderBytes = bytecode.Bytes)
            {
                ComPtr<IDirect3DPixelShader9> shader = default;
                D3D9Compat.Check(D3D9Compat.CreatePixelShader(this.handle, (uint*)shaderBytes, ref shader), "IDirect3DDevice9.CreatePixelShader");
                return new PixelShader(shader);
            }
        }

        internal VertexShader CreateVertexShader(ShaderBytecode bytecode)
        {
            ArgumentNullException.ThrowIfNull(bytecode);
            fixed (byte* shaderBytes = bytecode.Bytes)
            {
                ComPtr<IDirect3DVertexShader9> shader = default;
                D3D9Compat.Check(D3D9Compat.CreateVertexShader(this.handle, (uint*)shaderBytes, ref shader), "IDirect3DDevice9.CreateVertexShader");
                return new VertexShader(shader);
            }
        }

        internal VertexDeclaration CreateVertexDeclaration(VertexElement[] elements)
        {
            ArgumentNullException.ThrowIfNull(elements);
            Vertexelement9[] nativeElements = new Vertexelement9[elements.Length];
            for (int i = 0; i < elements.Length; i++)
            {
                nativeElements[i] = elements[i].ToNative();
            }

            fixed (Vertexelement9* nativeElementsPointer = nativeElements)
            {
                ComPtr<IDirect3DVertexDeclaration9> declaration = default;
                D3D9Compat.Check(D3D9Compat.CreateVertexDeclaration(this.handle, nativeElementsPointer, ref declaration), "IDirect3DDevice9.CreateVertexDeclaration");
                return new VertexDeclaration(declaration);
            }
        }

        public void Dispose()
        {
            this.pixelShader = null;
            this.vertexShader = null;
            this.vertexDeclaration = null;
            D3D9Compat.DisposeIfSet(this.handle);
            this.handle = default;
        }

        private void SetRenderState(RenderState state, uint value)
        {
            D3D9Compat.Check(D3D9Compat.SetRenderState(this.handle, (Renderstatetype)state, value), "IDirect3DDevice9.SetRenderState");
        }

        private void SetTextureStageState(int stage, TextureStage state, uint value)
        {
            D3D9Compat.Check(D3D9Compat.SetTextureStageState(this.handle, (uint)stage, (Texturestagestatetype)state, value), "IDirect3DDevice9.SetTextureStageState");
        }

        private void SetSamplerState(int stage, SamplerState state, uint value)
        {
            D3D9Compat.Check(D3D9Compat.SetSamplerState(this.handle, (uint)stage, (Samplerstatetype)state, value), "IDirect3DDevice9.SetSamplerState");
        }

        private static Version ToVersion(uint shaderVersion)
        {
            return new Version((int)((shaderVersion >> 8) & 0xFF), (int)(shaderVersion & 0xFF));
        }
    }

    internal unsafe sealed class SwapChain : IDisposable
    {
        private ComPtr<IDirect3DSwapChain9> handle;
        internal SwapChain(ComPtr<IDirect3DSwapChain9> handle)
        {
            this.handle = handle;
        }

        public Surface GetBackBuffer(int backBuffer)
        {
            ComPtr<IDirect3DSurface9> surface = default;
            D3D9Compat.Check(D3D9Compat.GetSwapChainBackBuffer(this.handle, (uint)Math.Max(0, backBuffer), BackbufferType.Mono, ref surface), "IDirect3DSwapChain9.GetBackBuffer");
            return new Surface(surface);
        }

        public void Present()
        {
            D3D9Compat.Check(D3D9Compat.PresentSwapChain(this.handle, null, null, IntPtr.Zero, null, 0), "IDirect3DSwapChain9.Present");
        }

        public void Dispose()
        {
            D3D9Compat.DisposeIfSet(this.handle);
            this.handle = default;
        }
    }

    internal unsafe sealed class Texture : IDisposable
    {
        private ComPtr<IDirect3DTexture9> handle;
        internal Texture(ComPtr<IDirect3DTexture9> handle)
        {
            this.handle = handle;
        }

        public bool IsDisposed => !D3D9Compat.HasHandle(this.handle);
        internal ComPtr<IDirect3DTexture9> Handle => this.handle;

        public Texture(Device device, int width, int height, int levels, Usage usage, D3D9Format format, Pool pool)
        {
            ArgumentNullException.ThrowIfNull(device);
            this.handle = device.CreateTexture(width, height, levels, usage, format, pool).ReleaseHandle();
        }

        public DataRectangle LockRectangle(int level, LockFlags flags)
        {
            LockedRect locked = default;
            D3D9Compat.Check(D3D9Compat.LockTexture(this.handle, (uint)level, ref locked, null, (uint)flags), "IDirect3DTexture9.LockRect");
            return new DataRectangle((IntPtr)locked.PBits, locked.Pitch);
        }

        public DataRectangle LockRectangle(int level, RawRectangle rectangle, LockFlags flags)
        {
            LockedRect locked = default;
            Box2D<int> nativeRectangle = rectangle.ToBox2D();
            D3D9Compat.Check(D3D9Compat.LockTexture(this.handle, (uint)level, ref locked, &nativeRectangle, (uint)flags), "IDirect3DTexture9.LockRect");
            return new DataRectangle((IntPtr)locked.PBits, locked.Pitch);
        }

        public void UnlockRectangle(int level)
        {
            D3D9Compat.Check(D3D9Compat.UnlockTexture(this.handle, (uint)level), "IDirect3DTexture9.UnlockRect");
        }

        public Surface GetSurfaceLevel(int level)
        {
            ComPtr<IDirect3DSurface9> surface = default;
            D3D9Compat.Check(D3D9Compat.GetSurfaceLevel(this.handle, (uint)level, ref surface), "IDirect3DTexture9.GetSurfaceLevel");
            return new Surface(surface);
        }

        public void Dispose()
        {
            D3D9Compat.DisposeIfSet(this.handle);
            this.handle = default;
        }

        private ComPtr<IDirect3DTexture9> ReleaseHandle()
        {
            ComPtr<IDirect3DTexture9> result = this.handle;
            this.handle = default;
            return result;
        }
    }

    internal unsafe sealed class VertexBuffer : IDisposable
    {
        private ComPtr<IDirect3DVertexBuffer9> handle;
        internal VertexBuffer(ComPtr<IDirect3DVertexBuffer9> handle)
        {
            this.handle = handle;
        }

        internal ComPtr<IDirect3DVertexBuffer9> Handle => this.handle;

        public void SetData<T>(int offsetBytes, ReadOnlySpan<T> data, LockFlags flags)
            where T : unmanaged
        {
            if (data.IsEmpty)
            {
                return;
            }

            uint byteCount = checked((uint)(data.Length * Unsafe.SizeOf<T>()));
            void* destination = null;
            D3D9Compat.Check(D3D9Compat.LockVertexBuffer(this.handle, (uint)Math.Max(0, offsetBytes), byteCount, &destination, (uint)flags), "IDirect3DVertexBuffer9.Lock");
            try
            {
                fixed (T* source = data)
                {
                    System.Buffer.MemoryCopy(source, destination, byteCount, byteCount);
                }
            }
            finally
            {
                D3D9Compat.Check(D3D9Compat.UnlockVertexBuffer(this.handle), "IDirect3DVertexBuffer9.Unlock");
            }
        }

        public void Dispose()
        {
            D3D9Compat.DisposeIfSet(this.handle);
            this.handle = default;
        }
    }

    internal unsafe sealed class IndexBuffer : IDisposable
    {
        private ComPtr<IDirect3DIndexBuffer9> handle;
        internal IndexBuffer(ComPtr<IDirect3DIndexBuffer9> handle)
        {
            this.handle = handle;
        }

        internal ComPtr<IDirect3DIndexBuffer9> Handle => this.handle;

        public void SetData<T>(int offsetBytes, ReadOnlySpan<T> data, LockFlags flags)
            where T : unmanaged
        {
            if (data.IsEmpty)
            {
                return;
            }

            uint byteCount = checked((uint)(data.Length * Unsafe.SizeOf<T>()));
            void* destination = null;
            D3D9Compat.Check(D3D9Compat.LockIndexBuffer(this.handle, (uint)Math.Max(0, offsetBytes), byteCount, &destination, (uint)flags), "IDirect3DIndexBuffer9.Lock");
            try
            {
                fixed (T* source = data)
                {
                    System.Buffer.MemoryCopy(source, destination, byteCount, byteCount);
                }
            }
            finally
            {
                D3D9Compat.Check(D3D9Compat.UnlockIndexBuffer(this.handle), "IDirect3DIndexBuffer9.Unlock");
            }
        }

        public void Dispose()
        {
            D3D9Compat.DisposeIfSet(this.handle);
            this.handle = default;
        }
    }

    internal unsafe sealed class Surface : IDisposable
    {
        private ComPtr<IDirect3DSurface9> handle;
        internal Surface(ComPtr<IDirect3DSurface9> handle)
        {
            this.handle = handle;
        }

        internal ComPtr<IDirect3DSurface9> Handle => this.handle;

        public static Surface CreateOffscreenPlain(Device device, int width, int height, D3D9Format format, Pool pool)
        {
            ArgumentNullException.ThrowIfNull(device);
            return device.CreateOffscreenPlainSurface(width, height, format, pool);
        }

        public DataRectangle LockRectangle(LockFlags flags)
        {
            LockedRect locked = default;
            D3D9Compat.Check(D3D9Compat.LockSurface(this.handle, ref locked, null, (uint)flags), "IDirect3DSurface9.LockRect");
            return new DataRectangle((IntPtr)locked.PBits, locked.Pitch);
        }

        public void UnlockRectangle()
        {
            D3D9Compat.Check(D3D9Compat.UnlockSurface(this.handle), "IDirect3DSurface9.UnlockRect");
        }

        public void Dispose()
        {
            D3D9Compat.DisposeIfSet(this.handle);
            this.handle = default;
        }
    }

    internal sealed class ShaderBytecode : IDisposable
    {
        public ShaderBytecode(byte[] bytes)
        {
            Bytes = bytes ?? throw new ArgumentNullException(nameof(bytes));
        }

        public byte[] Bytes { get; }

        public void Dispose()
        {
        }
    }

    internal unsafe sealed class PixelShader : IDisposable
    {
        private ComPtr<IDirect3DPixelShader9> handle;
        internal PixelShader(ComPtr<IDirect3DPixelShader9> handle)
        {
            this.handle = handle;
        }

        public PixelShader(Device device, ShaderBytecode bytecode)
        {
            ArgumentNullException.ThrowIfNull(device);
            using PixelShader shader = device.CreatePixelShader(bytecode);
            this.handle = shader.ReleaseHandle();
        }

        internal ComPtr<IDirect3DPixelShader9> Handle => this.handle;

        public void Dispose()
        {
            D3D9Compat.DisposeIfSet(this.handle);
            this.handle = default;
        }

        private ComPtr<IDirect3DPixelShader9> ReleaseHandle()
        {
            ComPtr<IDirect3DPixelShader9> result = this.handle;
            this.handle = default;
            return result;
        }
    }

    internal unsafe sealed class VertexShader : IDisposable
    {
        private ComPtr<IDirect3DVertexShader9> handle;
        internal VertexShader(ComPtr<IDirect3DVertexShader9> handle)
        {
            this.handle = handle;
        }

        public VertexShader(Device device, ShaderBytecode bytecode)
        {
            ArgumentNullException.ThrowIfNull(device);
            using VertexShader shader = device.CreateVertexShader(bytecode);
            this.handle = shader.ReleaseHandle();
        }

        internal ComPtr<IDirect3DVertexShader9> Handle => this.handle;

        public void Dispose()
        {
            D3D9Compat.DisposeIfSet(this.handle);
            this.handle = default;
        }

        private ComPtr<IDirect3DVertexShader9> ReleaseHandle()
        {
            ComPtr<IDirect3DVertexShader9> result = this.handle;
            this.handle = default;
            return result;
        }
    }

    internal unsafe sealed class VertexDeclaration : IDisposable
    {
        private ComPtr<IDirect3DVertexDeclaration9> handle;
        internal VertexDeclaration(ComPtr<IDirect3DVertexDeclaration9> handle)
        {
            this.handle = handle;
        }

        public VertexDeclaration(Device device, VertexElement[] elements)
        {
            ArgumentNullException.ThrowIfNull(device);
            using VertexDeclaration declaration = device.CreateVertexDeclaration(elements);
            this.handle = declaration.ReleaseHandle();
        }

        internal ComPtr<IDirect3DVertexDeclaration9> Handle => this.handle;

        public void Dispose()
        {
            D3D9Compat.DisposeIfSet(this.handle);
            this.handle = default;
        }

        private ComPtr<IDirect3DVertexDeclaration9> ReleaseHandle()
        {
            ComPtr<IDirect3DVertexDeclaration9> result = this.handle;
            this.handle = default;
            return result;
        }
    }

    internal static unsafe class D3D9Compat
    {
        public static IDirect3D9* Direct3DCreate9(uint sdkVersion)
        {
            return D3D9NativeLibrary.GetCreateDirect3D9()(sdkVersion);
        }

        public static int CreateDevice(ComPtr<IDirect3D9> direct3D, uint adapter, Devtype deviceType, IntPtr focusWindow, uint behaviorFlags, ref NativePresentParameters presentParameters, ref ComPtr<IDirect3DDevice9> device)
        {
            IDirect3DDevice9* result = null;
            int hresult;
            fixed (NativePresentParameters* presentParametersPointer = &presentParameters)
            {
                hresult = ((delegate* unmanaged[Stdcall]<IDirect3D9*, uint, Devtype, IntPtr, uint, NativePresentParameters*, IDirect3DDevice9**, int>)GetVTable(direct3D)[16])(direct3D.Handle, adapter, deviceType, focusWindow, behaviorFlags, presentParametersPointer, &result);
            }

            device = default;
            device.Handle = result;
            return hresult;
        }

        internal static bool SupportsFilteredTexture(ComPtr<IDirect3D9> api, Format format, uint usage = 0)
        {
            // D3DDISPLAYMODE contains width, height, refresh rate and adapter format.
            uint* mode = stackalloc uint[4];
            var getMode = (delegate* unmanaged[Stdcall]<IDirect3D9*, uint, uint*, int>)GetVTable(api)[8];
            var check = (delegate* unmanaged[Stdcall]<IDirect3D9*, uint, Devtype, uint, uint, uint, Format, int>)GetVTable(api)[10];
            const uint queryFilter = 0x20000, texture = 3;
            return getMode(api.Handle, 0, mode) >= 0 &&
                check(api.Handle, 0, (Devtype)DeviceType.Hardware, mode[3], usage, texture, format) >= 0 &&
                check(api.Handle, 0, (Devtype)DeviceType.Hardware, mode[3], queryFilter, texture, format) >= 0;
        }

        public static uint GetAvailableTextureMem(ComPtr<IDirect3DDevice9> device)
            => ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint>)GetVTable(device)[4])(device.Handle);

        public static int GetDeviceCaps(ComPtr<IDirect3DDevice9> device, ref Caps9 caps)
        {
            fixed (Caps9* capsPointer = &caps)
            {
                return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, Caps9*, int>)GetVTable(device)[7])(device.Handle, capsPointer);
            }
        }

        public static int CreateAdditionalSwapChain(ComPtr<IDirect3DDevice9> device, ref NativePresentParameters presentParameters, ref ComPtr<IDirect3DSwapChain9> swapChain)
        {
            IDirect3DSwapChain9* result = null;
            int hresult;
            fixed (NativePresentParameters* presentParametersPointer = &presentParameters)
            {
                hresult = ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, NativePresentParameters*, IDirect3DSwapChain9**, int>)GetVTable(device)[13])(device.Handle, presentParametersPointer, &result);
            }

            swapChain = default;
            swapChain.Handle = result;
            return hresult;
        }

        public static int TestCooperativeLevel(ComPtr<IDirect3DDevice9> device) =>
            ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, int>)GetVTable(device)[3])(device.Handle);

        public static int Reset(ComPtr<IDirect3DDevice9> device, ref NativePresentParameters presentParameters)
        {
            fixed (NativePresentParameters* presentParametersPointer = &presentParameters)
            {
                return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, NativePresentParameters*, int>)GetVTable(device)[16])(device.Handle, presentParametersPointer);
            }
        }

        public static int Present(ComPtr<IDirect3DDevice9> device, Box2D<int>* sourceRect, Box2D<int>* destinationRect, IntPtr destinationWindow, RGNData* dirtyRegion)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, Box2D<int>*, Box2D<int>*, IntPtr, RGNData*, int>)GetVTable(device)[17])(device.Handle, sourceRect, destinationRect, destinationWindow, dirtyRegion);
        }

        public static int GetBackBuffer(ComPtr<IDirect3DDevice9> device, uint swapChain, uint backBuffer, BackbufferType type, ref ComPtr<IDirect3DSurface9> surface)
        {
            IDirect3DSurface9* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, uint, BackbufferType, IDirect3DSurface9**, int>)GetVTable(device)[18])(device.Handle, swapChain, backBuffer, type, &result);
            surface = default;
            surface.Handle = result;
            return hresult;
        }

        public static int PresentSwapChain(ComPtr<IDirect3DSwapChain9> swapChain, Box2D<int>* sourceRect, Box2D<int>* destinationRect, IntPtr destinationWindow, RGNData* dirtyRegion, uint flags)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DSwapChain9*, Box2D<int>*, Box2D<int>*, IntPtr, RGNData*, uint, int>)GetVTable(swapChain)[3])(swapChain.Handle, sourceRect, destinationRect, destinationWindow, dirtyRegion, flags);
        }

        public static int GetSwapChainBackBuffer(ComPtr<IDirect3DSwapChain9> swapChain, uint backBuffer, BackbufferType type, ref ComPtr<IDirect3DSurface9> surface)
        {
            IDirect3DSurface9* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDirect3DSwapChain9*, uint, BackbufferType, IDirect3DSurface9**, int>)GetVTable(swapChain)[5])(swapChain.Handle, backBuffer, type, &result);
            surface = default;
            surface.Handle = result;
            return hresult;
        }

        public static int CreateTexture(ComPtr<IDirect3DDevice9> device, uint width, uint height, uint levels, uint usage, D3D9Format format, NativePool pool, ref ComPtr<IDirect3DTexture9> texture, void** sharedHandle)
        {
            IDirect3DTexture9* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, uint, uint, uint, D3D9Format, NativePool, IDirect3DTexture9**, void**, int>)GetVTable(device)[23])(device.Handle, width, height, levels, usage, format, pool, &result, sharedHandle);
            texture = default;
            texture.Handle = result;
            return hresult;
        }

        public static int CreateVertexBuffer(ComPtr<IDirect3DDevice9> device, uint length, uint usage, uint vertexFormat, NativePool pool, ref ComPtr<IDirect3DVertexBuffer9> vertexBuffer, IntPtr* sharedHandle)
        {
            IDirect3DVertexBuffer9* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, uint, uint, NativePool, IDirect3DVertexBuffer9**, IntPtr*, int>)GetVTable(device)[26])(device.Handle, length, usage, vertexFormat, pool, &result, sharedHandle);
            vertexBuffer = default;
            vertexBuffer.Handle = result;
            return hresult;
        }

        public static int CreateIndexBuffer(ComPtr<IDirect3DDevice9> device, uint length, uint usage, D3D9Format format, NativePool pool, ref ComPtr<IDirect3DIndexBuffer9> indexBuffer, IntPtr* sharedHandle)
        {
            IDirect3DIndexBuffer9* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, uint, D3D9Format, NativePool, IDirect3DIndexBuffer9**, IntPtr*, int>)GetVTable(device)[27])(device.Handle, length, usage, format, pool, &result, sharedHandle);
            indexBuffer = default;
            indexBuffer.Handle = result;
            return hresult;
        }

        public static int UpdateSurface(ComPtr<IDirect3DDevice9> device, IDirect3DSurface9* source, Box2D<int>* sourceRect, IDirect3DSurface9* destination, Vector2D<int>* destinationPoint)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, IDirect3DSurface9*, Box2D<int>*, IDirect3DSurface9*, Vector2D<int>*, int>)GetVTable(device)[30])(device.Handle, source, sourceRect, destination, destinationPoint);
        }

        public static int GetRenderTargetData(ComPtr<IDirect3DDevice9> device, IDirect3DSurface9* renderTarget, IDirect3DSurface9* destination)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, IDirect3DSurface9*, IDirect3DSurface9*, int>)GetVTable(device)[32])(device.Handle, renderTarget, destination);
        }

        public static int CreateOffscreenPlainSurface(ComPtr<IDirect3DDevice9> device, uint width, uint height, D3D9Format format, NativePool pool, ref ComPtr<IDirect3DSurface9> surface, void** sharedHandle)
        {
            IDirect3DSurface9* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, uint, D3D9Format, NativePool, IDirect3DSurface9**, void**, int>)GetVTable(device)[36])(device.Handle, width, height, format, pool, &result, sharedHandle);
            surface = default;
            surface.Handle = result;
            return hresult;
        }

        public static ComPtr<IDirect3DSurface9> CreateDepthSurface(ComPtr<IDirect3DDevice9> device, uint width, uint height, MultisampleType samples)
        {
            IDirect3DSurface9* surface = null;
            var create = (delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, uint, D3D9Format, MultisampleType, uint, int, IDirect3DSurface9**, void*, int>)GetVTable(device)[29];
            int result = create(device.Handle, width, height, D3D9Format.D24S8, samples, 0, 0, &surface, null);
            // Some older adapters expose only D16. Preserve allocation/device-loss errors.
            if (result == unchecked((int)0x8876086A) || result == unchecked((int)0x8876086C))
                result = create(device.Handle, width, height, D3D9Format.D16, samples, 0, 0, &surface, null);
            Check(result, "IDirect3DDevice9.CreateDepthStencilSurface");
            return new() { Handle = surface };
        }

        public static int SetDepthSurface(ComPtr<IDirect3DDevice9> device, IDirect3DSurface9* surface) =>
            ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, IDirect3DSurface9*, int>)GetVTable(device)[39])(device.Handle, surface);

        public static int SetRenderTarget(ComPtr<IDirect3DDevice9> device, uint index, IDirect3DSurface9* renderTarget)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, IDirect3DSurface9*, int>)GetVTable(device)[37])(device.Handle, index, renderTarget);
        }

        public static int BeginScene(ComPtr<IDirect3DDevice9> device)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, int>)GetVTable(device)[41])(device.Handle);
        }

        public static int EndScene(ComPtr<IDirect3DDevice9> device)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, int>)GetVTable(device)[42])(device.Handle);
        }

        public static int Clear(ComPtr<IDirect3DDevice9> device, uint count, NativeRect* rects, uint flags, uint color, float z, uint stencil)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, NativeRect*, uint, uint, float, uint, int>)GetVTable(device)[43])(device.Handle, count, rects, flags, color, z, stencil);
        }

        public static int SetViewport(ComPtr<IDirect3DDevice9> device, ref NativeViewport viewport)
        {
            fixed (NativeViewport* viewportPointer = &viewport)
            {
                return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, NativeViewport*, int>)GetVTable(device)[47])(device.Handle, viewportPointer);
            }
        }

        public static int SetRenderState(ComPtr<IDirect3DDevice9> device, Renderstatetype state, uint value)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, Renderstatetype, uint, int>)GetVTable(device)[57])(device.Handle, state, value);
        }

        public static int SetTexture(ComPtr<IDirect3DDevice9> device, uint stage, IDirect3DBaseTexture9* texture)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, IDirect3DBaseTexture9*, int>)GetVTable(device)[65])(device.Handle, stage, texture);
        }

        public static int SetTextureStageState(ComPtr<IDirect3DDevice9> device, uint stage, Texturestagestatetype state, uint value)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, Texturestagestatetype, uint, int>)GetVTable(device)[67])(device.Handle, stage, state, value);
        }

        public static int SetSamplerState(ComPtr<IDirect3DDevice9> device, uint sampler, Samplerstatetype state, uint value)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, Samplerstatetype, uint, int>)GetVTable(device)[69])(device.Handle, sampler, state, value);
        }

        public static int SetScissorRect(ComPtr<IDirect3DDevice9> device, ref Box2D<int> rect)
        {
            fixed (Box2D<int>* rectPointer = &rect)
            {
                return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, Box2D<int>*, int>)GetVTable(device)[75])(device.Handle, rectPointer);
            }
        }

        public static int DrawPrimitiveUP(ComPtr<IDirect3DDevice9> device, Primitivetype primitiveType, uint primitiveCount, void* vertexData, uint vertexStride)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, Primitivetype, uint, void*, uint, int>)GetVTable(device)[83])(device.Handle, primitiveType, primitiveCount, vertexData, vertexStride);
        }

        public static int DrawPrimitive(ComPtr<IDirect3DDevice9> device, Primitivetype primitiveType, uint startVertex, uint primitiveCount)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, Primitivetype, uint, uint, int>)GetVTable(device)[81])(device.Handle, primitiveType, startVertex, primitiveCount);
        }

        public static int DrawIndexedPrimitive(ComPtr<IDirect3DDevice9> device, Primitivetype primitiveType, int baseVertexIndex, uint minimumVertexIndex, uint vertexCount, uint startIndex, uint primitiveCount)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, Primitivetype, int, uint, uint, uint, uint, int>)GetVTable(device)[82])(device.Handle, primitiveType, baseVertexIndex, minimumVertexIndex, vertexCount, startIndex, primitiveCount);
        }

        public static int SetStreamFrequency(ComPtr<IDirect3DDevice9> device, uint stream, uint frequency) =>
            ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, uint, int>)GetVTable(device)[102])(device.Handle, stream, frequency);

        public static int SetStreamSource(ComPtr<IDirect3DDevice9> device, uint streamNumber, IDirect3DVertexBuffer9* streamData, uint offsetInBytes, uint stride)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, IDirect3DVertexBuffer9*, uint, uint, int>)GetVTable(device)[100])(device.Handle, streamNumber, streamData, offsetInBytes, stride);
        }

        public static int SetIndices(ComPtr<IDirect3DDevice9> device, IDirect3DIndexBuffer9* indexData)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, IDirect3DIndexBuffer9*, int>)GetVTable(device)[104])(device.Handle, indexData);
        }

        public static int CreateVertexDeclaration(ComPtr<IDirect3DDevice9> device, Vertexelement9* elements, ref ComPtr<IDirect3DVertexDeclaration9> declaration)
        {
            IDirect3DVertexDeclaration9* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, Vertexelement9*, IDirect3DVertexDeclaration9**, int>)GetVTable(device)[86])(device.Handle, elements, &result);
            declaration = default;
            declaration.Handle = result;
            return hresult;
        }

        public static int SetVertexDeclaration(ComPtr<IDirect3DDevice9> device, IDirect3DVertexDeclaration9* declaration)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, IDirect3DVertexDeclaration9*, int>)GetVTable(device)[87])(device.Handle, declaration);
        }

        public static int SetFVF(ComPtr<IDirect3DDevice9> device, uint vertexFormat)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, int>)GetVTable(device)[89])(device.Handle, vertexFormat);
        }

        public static int CreateVertexShader(ComPtr<IDirect3DDevice9> device, uint* function, ref ComPtr<IDirect3DVertexShader9> shader)
        {
            IDirect3DVertexShader9* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint*, IDirect3DVertexShader9**, int>)GetVTable(device)[91])(device.Handle, function, &result);
            shader = default;
            shader.Handle = result;
            return hresult;
        }

        public static int SetVertexShader(ComPtr<IDirect3DDevice9> device, IDirect3DVertexShader9* shader)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, IDirect3DVertexShader9*, int>)GetVTable(device)[92])(device.Handle, shader);
        }

        public static int SetVertexShaderConstantF(ComPtr<IDirect3DDevice9> device, uint startRegister, float* data, uint vectorCount)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, float*, uint, int>)GetVTable(device)[94])(device.Handle, startRegister, data, vectorCount);
        }

        public static int CreatePixelShader(ComPtr<IDirect3DDevice9> device, uint* function, ref ComPtr<IDirect3DPixelShader9> shader)
        {
            IDirect3DPixelShader9* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint*, IDirect3DPixelShader9**, int>)GetVTable(device)[106])(device.Handle, function, &result);
            shader = default;
            shader.Handle = result;
            return hresult;
        }

        public static int SetPixelShader(ComPtr<IDirect3DDevice9> device, IDirect3DPixelShader9* shader)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, IDirect3DPixelShader9*, int>)GetVTable(device)[107])(device.Handle, shader);
        }

        public static int SetPixelShaderConstantF(ComPtr<IDirect3DDevice9> device, uint startRegister, float* data, uint vectorCount)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DDevice9*, uint, float*, uint, int>)GetVTable(device)[109])(device.Handle, startRegister, data, vectorCount);
        }

        public static int GetSurfaceLevel(ComPtr<IDirect3DTexture9> texture, uint level, ref ComPtr<IDirect3DSurface9> surface)
        {
            IDirect3DSurface9* result = null;
            int hresult = ((delegate* unmanaged[Stdcall]<IDirect3DTexture9*, uint, IDirect3DSurface9**, int>)GetVTable(texture)[18])(texture.Handle, level, &result);
            surface = default;
            surface.Handle = result;
            return hresult;
        }

        public static int LockTexture(ComPtr<IDirect3DTexture9> texture, uint level, ref LockedRect lockedRect, Box2D<int>* rect, uint flags)
        {
            fixed (LockedRect* lockedRectPointer = &lockedRect)
            {
                return ((delegate* unmanaged[Stdcall]<IDirect3DTexture9*, uint, LockedRect*, Box2D<int>*, uint, int>)GetVTable(texture)[19])(texture.Handle, level, lockedRectPointer, rect, flags);
            }
        }

        public static int UnlockTexture(ComPtr<IDirect3DTexture9> texture, uint level)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DTexture9*, uint, int>)GetVTable(texture)[20])(texture.Handle, level);
        }

        public static int LockSurface(ComPtr<IDirect3DSurface9> surface, ref LockedRect lockedRect, Box2D<int>* rect, uint flags)
        {
            fixed (LockedRect* lockedRectPointer = &lockedRect)
            {
                return ((delegate* unmanaged[Stdcall]<IDirect3DSurface9*, LockedRect*, Box2D<int>*, uint, int>)GetVTable(surface)[13])(surface.Handle, lockedRectPointer, rect, flags);
            }
        }

        public static int UnlockSurface(ComPtr<IDirect3DSurface9> surface)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DSurface9*, int>)GetVTable(surface)[14])(surface.Handle);
        }

        public static int LockVertexBuffer(ComPtr<IDirect3DVertexBuffer9> vertexBuffer, uint offsetToLock, uint sizeToLock, void** data, uint flags)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DVertexBuffer9*, uint, uint, void**, uint, int>)GetVTable(vertexBuffer)[11])(vertexBuffer.Handle, offsetToLock, sizeToLock, data, flags);
        }

        public static int UnlockVertexBuffer(ComPtr<IDirect3DVertexBuffer9> vertexBuffer)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DVertexBuffer9*, int>)GetVTable(vertexBuffer)[12])(vertexBuffer.Handle);
        }

        public static int LockIndexBuffer(ComPtr<IDirect3DIndexBuffer9> indexBuffer, uint offsetToLock, uint sizeToLock, void** data, uint flags)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DIndexBuffer9*, uint, uint, void**, uint, int>)GetVTable(indexBuffer)[11])(indexBuffer.Handle, offsetToLock, sizeToLock, data, flags);
        }

        public static int UnlockIndexBuffer(ComPtr<IDirect3DIndexBuffer9> indexBuffer)
        {
            return ((delegate* unmanaged[Stdcall]<IDirect3DIndexBuffer9*, int>)GetVTable(indexBuffer)[12])(indexBuffer.Handle);
        }

        public static void Check(int result, string operation)
        {
            if (result < 0)
            {
                throw new D3D9Exception(result, operation);
            }
        }

        public static bool HasHandle<T>(ComPtr<T> value)
            where T : unmanaged
        {
            return value.Handle != null;
        }

        public static void DisposeIfSet<T>(ComPtr<T> value)
            where T : unmanaged
        {
            if (HasHandle(value))
            {
                ((delegate* unmanaged[Stdcall]<T*, uint>)GetVTable(value)[2])(value.Handle);
            }
        }

        internal static void** GetVTable<T>(ComPtr<T> value)
            where T : unmanaged
        {
            return *(void***)value.Handle;
        }
    }
}
