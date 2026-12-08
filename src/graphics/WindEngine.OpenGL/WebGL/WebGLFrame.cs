#nullable enable
using System.Runtime.InteropServices;

namespace WindEngine
{
    internal enum WebGLPrimitiveType
    {
        Triangles,
        Lines
    }

    internal enum WebGLShaderType
    {
        Standard
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal readonly struct WebGLVertex
    {
        public WebGLVertex(float x, float y, float u, float v, byte red, byte green, byte blue, byte alpha)
        {
            this.X = x;
            this.Y = y;
            this.U = u;
            this.V = v;
            this.Red = red;
            this.Green = green;
            this.Blue = blue;
            this.Alpha = alpha;
        }

        public readonly float X;
        public readonly float Y;
        public readonly float U;
        public readonly float V;
        public readonly byte Red;
        public readonly byte Green;
        public readonly byte Blue;
        public readonly byte Alpha;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct WebGLDrawCommand
    {
        public int ShaderType;
        public int PrimitiveType;
        public int TargetId;
        public int TargetWidth;
        public int TargetHeight;
        public int TextureId;
        public int FirstVertex;
        public int VertexCount;
        public int DrawMode;
        public int ScissorEnabled;
        public int ScissorX;
        public int ScissorY;
        public int ScissorWidth;
        public int ScissorHeight;
        public RenderEffectParameterSnapshot Constants;
        public ColorTargetIds Targets;
        public ShaderTextureIds Textures;
    }

    internal sealed class WebGLTexture
    {
        public WebGLTexture(WebGLGraphicsDriver driver, int id, int width, int height, bool isRenderTarget)
        {
            Driver = driver ?? throw new ArgumentNullException(nameof(driver));
            Id = id;
            Width = Math.Max(1, width);
            Height = Math.Max(1, height);
            IsRenderTarget = isRenderTarget;
        }

        public WebGLGraphicsDriver Driver { get; }
        public int Id { get; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool IsRenderTarget { get; set; }
        public bool HasRenderTargetContent { get; set; }
        public int RenderTargetBitsVersion { get; set; } = int.MinValue;
        public bool AllocatedOnGpu { get; set; }
        public bool IsDisposed { get; set; }
        public int UploadedBitsVersion { get; set; } = -1;
        public bool HasExternalContent { get; set; }
    }

    internal readonly record struct WebGLTarget(int Id, int Width, int Height, int OffsetX, int OffsetY, WebGLTexture? Texture, int BitsVersion, bool IsScreen, ScreenScales? Scales);
    internal readonly record struct WebGLSource(int TextureId, int Width, int Height, int OffsetX, int OffsetY, double SourceWidth, double SourceHeight, double InvScale, bool FlipY);
    internal readonly record struct RectF(double X, double Y, double Width, double Height);
    internal readonly record struct VertexColor(byte Red, byte Green, byte Blue, byte Alpha);
}
