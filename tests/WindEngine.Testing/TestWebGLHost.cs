using WindEngine.Graphics.OpenGL.WebGL;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace WindEngine;

[SupportedOSPlatform("browser")]
internal sealed partial class TestWebGLHost : IWebGLGraphicsHost
{
    public bool AllocateTexture(int id, int width, int height) => Allocate(id, width, height);
    public bool UploadTexture(int id, int width, int height, uint format, nint data, int length, int x, int y, int w, int h)
        => Upload(id, width, height, (int)format, (int)data, length, x, y, w, h);
    public bool ReadTexture(int id, int width, int height, nint address, int length)
        => Read(id, width, height, (int)address, length);
    public void DeleteTexture(int id) => Delete(id);
    public void Clear(int id, int width, int height, int x, int y, int w, int h, float r, float g, float b, float a)
        => ClearTarget(id, width, height, x, y, w, h, r, g, b, a);
    public void SubmitDraws(nint vertices, int count, nint commands, int commandCount)
        => Submit((int)vertices, count, (int)commands, commandCount);
    public int CreateRenderEffectProgram(string vertex, string fragment, string layout) => CreateProgram(vertex, fragment, layout);
    public void DeleteRenderEffectProgram(int id) => DeleteProgram(id);
    public void Flush() => FlushGL();
    public void SetCursor(string cursor) { }
    public void SetFullScreen(bool fullScreen) { }

    [JSImport("globalThis.windTest.allocateTexture")]
    private static partial bool Allocate(int id, int width, int height);
    [JSImport("globalThis.windTest.uploadTextureFromWasm")]
    private static partial bool Upload(int id, int width, int height, int format, int data, int length, int x, int y, int w, int h);
    [JSImport("globalThis.windTest.readTextureFromWasm")]
    private static partial bool Read(int id, int width, int height, int address, int length);
    [JSImport("globalThis.windTest.deleteTexture")]
    private static partial void Delete(int id);
    [JSImport("globalThis.windTest.clearWebGL")]
    private static partial void ClearTarget(int id, int width, int height, int x, int y, int w, int h, double r, double g, double b, double a);
    [JSImport("globalThis.windTest.submitDrawsFromWasm")]
    private static partial void Submit(int vertices, int count, int commands, int commandCount);
    [JSImport("globalThis.windTest.createRenderEffectProgram")]
    private static partial int CreateProgram(string vertex, string fragment, string layout);
    [JSImport("globalThis.windTest.deleteRenderEffectProgram")]
    private static partial void DeleteProgram(int id);
    [JSImport("globalThis.windTest.flushWebGL")]
    private static partial void FlushGL();
}
