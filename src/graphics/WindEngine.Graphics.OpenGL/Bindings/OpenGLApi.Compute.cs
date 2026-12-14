namespace WindEngine.Graphics.OpenGL.Bindings;

public sealed unsafe partial class OpenGLApi
{
    private const GLEnum Rgba8Image = (GLEnum)0x8058;
    private GlProc31 dispatchCompute;
    private GlProc09 memoryBarrier;
    private GlProc54 bindImageTexture;
    private GlProc50 texStorage2D;
    private GlProc55 mapBufferRange;
    private GlProc56 unmapBuffer;
    private GlProc57 getIntegerIndexed;

    internal bool TryInitializeCompute()
    {
        try
        {
            dispatchCompute = BindGlProc31(Resolve("glDispatchCompute"));
            memoryBarrier = BindGlProc09(Resolve("glMemoryBarrier"));
            bindImageTexture = BindGlProc54(Resolve("glBindImageTexture"));
            texStorage2D = BindGlProc50(Resolve("glTexStorage2D"));
            mapBufferRange = BindGlProc55(Resolve("glMapBufferRange"));
            unmapBuffer = BindGlProc56(Resolve("glUnmapBuffer"));
            getIntegerIndexed = BindGlProc57(Resolve("glGetIntegeri_v"));
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        catch (MissingMethodException)
        {
            return false;
        }
    }

    internal int GetComputeLimit(GLEnum name, uint index)
    {
        int value = 0;
        getIntegerIndexed(name, index, &value);
        return value;
    }

    internal void AllocateComputeImage(int width, int height) => texStorage2D(GLEnum.Texture2D, 1, Rgba8Image, width, height);
    internal void BindComputeImage(uint index, uint texture) => bindImageTexture(index, texture, 0, 0, 0, (GLEnum)0x88BA, Rgba8Image);
    internal void DispatchCompute(uint x, uint y, uint z) => dispatchCompute(x, y, z);
    internal void ComputeMemoryBarrier(bool supportsStorageBuffers)
    {
        const uint textureFetch = 0x8, shaderImage = 0x20, textureUpdate = 0x100, bufferUpdate = 0x200,
            framebuffer = 0x400, shaderStorage = 0x2000;
        memoryBarrier(textureFetch | shaderImage | textureUpdate | bufferUpdate | framebuffer |
            (supportsStorageBuffers ? shaderStorage : 0));
    }

    internal void* MapBufferForRead(GLEnum target, int length) => mapBufferRange(target, 0, length, 1);
    internal bool UnmapBuffer(GLEnum target) => unmapBuffer(target) != 0;
}
