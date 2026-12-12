using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.OpenGL.WebGL;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.WebGPU;
using WindEngine;
using WindEngine.Resources;
using WindEngine.Build;

internal static class BrowserTextureTests
{
    public static void FullScreenState()
    {
        var host = new TextureHost();
        using var gl = new WebGLGraphicsDriver(host, 16, 16);
        using var gpu = new WebGPUGraphicsDriver(host, 16, 16);
        foreach (IGraphicsDriver driver in new IGraphicsDriver[] { gl, gpu })
        {
            Check(driver.CanToggleFullScreen && !driver.IsFullScreen, "available in windowed mode");
            driver.SetFullScreen(true);
            Check(!driver.IsFullScreen, "pending or rejected request must stay windowed");
        }
        gl.SetFullScreenState(true);
        gpu.SetFullScreenState(true);
        Check(gl.IsFullScreen && gpu.IsFullScreen, "browser confirmed fullscreen");
        gl.SetFullScreenState(false);
        gpu.SetFullScreenState(false);
        Check(!gl.IsFullScreen && !gpu.IsFullScreen, "user exited fullscreen");
    }

    public static void GroupLifetime()
    {
        var glHost = new TextureHost();
        using var gl = new WebGLGraphicsDriver(glHost, 16, 16);
        Verify(glHost, gl, gl.Present);
        var gpuHost = new TextureHost();
        using var gpu = new WebGPUGraphicsDriver(gpuHost, 16, 16);
        Verify(gpuHost, gpu, gpu.Present);
        try
        {
            using var invalid = gpu.CreateImage(1, 1);
            throw new InvalidOperationException("The context did not release the WebGPU driver.");
        }
        catch (ObjectDisposedException) { }

        using var updates = new WebGPUGraphicsDriver(gpuHost, 16, 16);
        byte[] pair = [255,0,0,255,0,255,0,255];
        using var image = updates.CreateAssetTexture("rgba8888",[new(2,1,0,8,8)],pair);
        int deletes = gpuHost.Deletes;
        updates.SetImageData(image,new Rect(1,0,1,1),new byte[]{0,0,255,255});
        Check(gpuHost.Deletes == deletes,"A partial update destroyed the original WebGPU allocation");
        updates.Dispose();
        Check(image.IsDisposed && gpuHost.Deletes == deletes + 2, "Device shutdown releases outstanding textures and its back buffer");
    }

    private static void Verify(TextureHost host, IGraphicsDriver driver, Action present)
    {
        byte[] pixels = [255, 0, 0, 255, 0, 255, 0, 255];
        var packed = new TestCatalog("actors", [TestCatalog.Image("Page", "hero", 2, 1, pixels)]);
        using var render = new RenderContext(driver);
        using var resources = new ResourceManager();
        resources.Register(new ImageResourceLoader(render));
        resources.Register(new BinaryResourceLoader());
        resources.Mount(packed.Open());
        var page = resources.Get<Image>(new("actors", "Page"));
        Image owner;
        var graphics = render.CreateGraphics();
        using (page.Load())
        {
            Image released;
            using (var preview = page.Load())
            {
                released = preview.Value;
                owner = released.GetRenderSource();
                Check(!owner.IsDisposed && released.Width == 2, "independent image view");
            }
            Check(!released.IsDisposed && !owner.IsDisposed, "the other lease pins the same page");
            int uploads = host.Uploads;
            using (var reselected = page.Load())
            {
                Check(!owner.IsDisposed && ReferenceEquals(owner, reselected.Value.GetRenderSource()), "reselection reuses the group texture");
                driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
                graphics.DrawImage(reselected.Value, 0, 0);
                driver.EndFrame();
                present();
                Check(host.Draws > 0, "reacquired texture submitted to the browser backend");
                Check(host.Deletes == 0 && uploads > 0 && host.Uploads == uploads, "no delete or reupload while another group lease is held");
            }
        }
        Check(owner.IsDisposed && host.Deletes == 1, "last group release deletes exactly one texture");
        int firstUploads = host.Uploads;
        using (var battle = page.Load())
            Check(!battle.Value.IsDisposed && !ReferenceEquals(owner, battle.Value.GetRenderSource()) && host.Uploads > firstUploads, "group reload uploads a fresh texture");
        Check(host.Deletes == 2, "reloaded texture released once");
        graphics.PrepareForReuse();
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class TextureHost : IWebGLGraphicsHost, IWebGPUGraphicsHost
    {
        public int Deletes { get; private set; }
        public int Uploads { get; private set; }
        public int Draws { get; private set; }
        public bool IsTextureFormatSupported(uint format) => true;
        public bool AllocateTexture(int id, int width, int height) => true;
        public bool UploadTexture(int id, int width, int height, uint format, nint data, int byteLength, int x, int y, int uploadWidth, int uploadHeight)
        {
            Uploads++;
            return data != 0 && byteLength > 0;
        }
        public bool UploadAssetMip(int id, string encoding, int level, int levels, int width, int height, nint data, int length)
        {
            Uploads++;
            return data != 0 && length > 0;
        }
        public void DeleteTexture(int id) => Deletes++;
        public bool ReadTexture(int id, int width, int height, nint destination, int byteLength) => throw new NotSupportedException();
        public void Clear(int targetId, int targetWidth, int targetHeight, int x, int y, int width, int height, float red, float green, float blue, float alpha) => throw new NotSupportedException();
        public void SubmitDraws(nint vertices, int vertexCount, nint commands, int commandCount)
        {
            if (vertexCount > 0 && commandCount > 0) Draws++;
        }
        public int CreateRenderEffectProgram(string vertexShaderSource, string fragmentShaderSource, string parameterLayout) => throw new NotSupportedException();
        public int CreateRenderEffectProgram(string vertexShaderSource, string vertexEntryPoint, string fragmentShaderSource, string fragmentEntryPoint) => throw new NotSupportedException();
        public void DeleteRenderEffectProgram(int programId) => throw new NotSupportedException();
        public void Flush() { }
        public void SetCursor(string cursor) { }
        public bool CanToggleFullScreen => true;
        public void SetFullScreen(bool fullScreen) { }
    }
}
