namespace WindEngine.Graphics.OpenGL.Bindings;

public sealed unsafe partial class OpenGLApi
{
    private const GLEnum Rgba8Image = (GLEnum)0x8058;
    private delegate* unmanaged<uint, uint, uint, void> dispatchCompute;
    private delegate* unmanaged<uint, void> memoryBarrier;
    private delegate* unmanaged<uint, uint, int, byte, int, GLEnum, GLEnum, void> bindImageTexture;
    private delegate* unmanaged<GLEnum, int, GLEnum, int, int, void> texStorage2D;
    private delegate* unmanaged<GLEnum, nint, nint, uint, void*> mapBufferRange;
    private delegate* unmanaged<GLEnum, byte> unmapBuffer;
    private delegate* unmanaged<GLEnum, uint, int*, void> getIntegerIndexed;

    internal bool TryInitializeCompute()
    {
        try
        {
            dispatchCompute = (delegate* unmanaged<uint, uint, uint, void>)Resolve("glDispatchCompute");
            memoryBarrier = (delegate* unmanaged<uint, void>)Resolve("glMemoryBarrier");
            bindImageTexture = (delegate* unmanaged<uint, uint, int, byte, int, GLEnum, GLEnum, void>)Resolve("glBindImageTexture");
            texStorage2D = (delegate* unmanaged<GLEnum, int, GLEnum, int, int, void>)Resolve("glTexStorage2D");
            mapBufferRange = (delegate* unmanaged<GLEnum, nint, nint, uint, void*>)Resolve("glMapBufferRange");
            unmapBuffer = (delegate* unmanaged<GLEnum, byte>)Resolve("glUnmapBuffer");
            getIntegerIndexed = (delegate* unmanaged<GLEnum, uint, int*, void>)Resolve("glGetIntegeri_v");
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
