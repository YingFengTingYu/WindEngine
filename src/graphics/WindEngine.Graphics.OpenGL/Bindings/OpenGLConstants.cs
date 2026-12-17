// OpenGL / OpenGL ES ABI constants used by WindEngine.
// https://registry.khronos.org/OpenGL/
namespace WindEngine.Graphics.OpenGL.Bindings
{
    public enum ClearBufferMask : uint
    {
        ColorBufferBit = 0x4000,
        DepthBufferBit = 0x0100,
    }

    public enum GLEnum : uint
    {
        MaxTextureSize = 0x0D33,
        MaxVertexUniformComponents = 0x8B4A,
        MaxVertexUniformVectors = 0x8DFB,
        NoError = 0x0,
        FramebufferBinding = 0x8CA6,
        MajorVersion = 0x821B,
        MinorVersion = 0x821C,
        Texture2D = 0xDE1,
        TextureMinFilter = 0x2801,
        Nearest = 0x2600,
        Linear = 0x2601,
        TextureMagFilter = 0x2800,
        TextureWrapS = 0x2802,
        Clamp = 0x2900,
        ClampToEdge = 0x812F,
        Repeat = 0x2901,
        TextureWrapT = 0x2803,
        Framebuffer = 0x8D40,
        ColorAttachment0 = 0x8CE0,
        FramebufferComplete = 0x8CD5,
        Renderbuffer = 0x8D41,
        ReadFramebuffer = 0x8CA8,
        DrawFramebuffer = 0x8CA9,
        RenderbufferSamples = 0x8CAB,
        MaxSamples = 0x8D57,
        Rgba8 = 0x8058,
        DepthAttachment = 0x8D00,
        DepthComponent16 = 0x81A5,
        DepthComponent24 = 0x81A6,
        UniformBuffer = 0x8A11,
        DynamicDraw = 0x88E8,
        One = 0x1,
        SrcAlpha = 0x302,
        OneMinusSrcAlpha = 0x303,
        DstAlpha = 0x304,
        ElementArrayBuffer = 0x8893,
        StaticDraw = 0x88E4,
        DstColor = 0x306,
        OneMinusSrcColor = 0x301,
        ArrayBuffer = 0x8892,
        NumExtensions = 0x821D,
    }

    public enum StringName : uint
    {
        Version = 0x1F02,
        Vendor = 0x1F00,
        Renderer = 0x1F01,
        Extensions = 0x1F03,
    }

    public enum InternalFormat : uint
    {
        Rgba = 0x1908,
        Rgb = 0x1907,
    }

    public enum PixelType : uint
    {
        UnsignedByte = 0x1401,
    }

    public enum PixelStoreParameter : uint
    {
        UnpackAlignment = 0xCF5,
    }

    public enum EnableCap : uint
    {
        Blend = 0xBE2,
        DepthTest = 0xB71,
        CullFace = 0xB44,
        ScissorTest = 0xC11,
    }

    public enum ShaderType : uint
    {
        VertexShader = 0x8B31,
        FragmentShader = 0x8B30,
    }

    public enum ProgramPropertyARB : uint
    {
        LinkStatus = 0x8B82,
        ActiveUniformBlocks = 0x8A36,
        InfoLogLength = 0x8B84,
    }

    public enum ShaderParameterName : uint
    {
        CompileStatus = 0x8B81,
        InfoLogLength = 0x8B84,
    }

    public enum PrimitiveType : uint
    {
        Triangles = 0x4,
        Lines = 0x1,
    }

    public enum DrawElementsType : uint
    {
        UnsignedShort = 0x1403,
        UnsignedInt = 0x1405,
    }

    public enum VertexAttribPointerType : uint
    {
        Float = 0x1406,
        UnsignedByte = 0x1401,
        UnsignedShort = 0x1403,
    }

    public enum PixelFormat : uint
    {
        Rgba = 0x1908,
        Rgb = 0x1907,
    }
}
