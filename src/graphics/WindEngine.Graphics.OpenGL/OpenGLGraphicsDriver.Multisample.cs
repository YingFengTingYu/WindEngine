using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.OpenGL.Bindings;

namespace WindEngine.Graphics.OpenGL;

public unsafe partial class OpenGLGraphicsDriver
{
    private OpenGLTexture multisampleTarget;
    private bool multisampleDirty;

    DeviceImage IMultisampleRenderTargetDriver.TryCreateMultisampleRenderTarget(int width, int height) =>
        this.host.IsRenderThread ? TryCreateMultisampleRenderTarget(width, height)
            : InvokeOnRenderThread(() => TryCreateMultisampleRenderTarget(width, height));

    private DeviceImage TryCreateMultisampleRenderTarget(int width, int height)
    {
        if (gl.FixedFunction) return null;
        string suffix = "";
        if (this.isOpenGLES && RenderEffectApiVersion < 300)
        {
            if (!IsExtensionPresent("GL_OES_rgb8_rgba8") ||
                !IsExtensionPresent("GL_ANGLE_framebuffer_multisample") ||
                !IsExtensionPresent("GL_ANGLE_framebuffer_blit"))
                return null;
            suffix = "ANGLE";
        }

        const int samples = IMultisampleRenderTargetDriver.SampleCount;
        if (!this.gl.LoadMultisampleFunctions(suffix) || this.gl.GetInteger(GLEnum.MaxSamples) < samples)
            return null;

        SubmitPendingDraws();
        uint framebuffer = this.gl.GenFramebuffer();
        uint color = this.gl.GenRenderbuffer();
        uint depth = this.gl.GenRenderbuffer();
        try
        {
            if (framebuffer == 0 || color == 0 || depth == 0) return null;
            BindFramebuffer(framebuffer);
            this.gl.BindRenderbuffer(color);
            if (this.gl.AllocateMultisampleBuffer(GLEnum.Rgba8, samples, width, height) != samples) return null;
            this.gl.AttachColorBuffer(color);
            this.gl.BindRenderbuffer(depth);
            if (this.gl.AllocateMultisampleBuffer(GLEnum.DepthComponent16, samples, width, height) != samples) return null;
            this.gl.AttachDepth(depth);
            if (this.gl.CheckFramebufferStatus(GLEnum.Framebuffer) != GLEnum.FramebufferComplete) return null;

            OpenGLTexture target = CreateNativeTexture(width, height, true);
            target.MultisampleFramebuffer = framebuffer;
            target.MultisampleColor = color;
            target.DepthBufferId = depth;
            framebuffer = color = depth = 0;
            try { return new OpenGLDeviceImage(this, target); }
            catch { target.Dispose(); throw; }
        }
        finally
        {
            this.gl.BindRenderbuffer(0);
            BindCurrentFramebuffer();
            if (framebuffer != 0) this.gl.DeleteFramebuffer(framebuffer);
            if (color != 0) this.gl.DeleteRenderbuffer(color);
            if (depth != 0) this.gl.DeleteRenderbuffer(depth);
        }
    }

    private void ResolveMultisampleTarget()
    {
        if (!this.multisampleDirty) return;
        OpenGLTexture target = this.multisampleTarget;
        ApplyScissor(false, default);
        this.gl.BindFramebuffer(GLEnum.ReadFramebuffer, target.MultisampleFramebuffer);
        this.gl.BindFramebuffer(GLEnum.DrawFramebuffer, target.FramebufferId);
        this.gl.ResolveColor(target.Width, target.Height);
        this.appliedFramebuffer = InvalidStateObject;
        this.multisampleDirty = false;
    }
}
