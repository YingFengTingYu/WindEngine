using WindEngine.Platforms.iOS.Input;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.iOS
{
    using CoreGraphics;
    using GLKit;
    using ObjCRuntime;
    using OpenGLES;
    using WindEngine;
    using WindEngine.Graphics.OpenGL.Bindings;
    using GL = WindEngine.Graphics.OpenGL.Bindings.OpenGLApi;
    using UIKit;

#pragma warning disable CA1422
    internal sealed class IOSOpenGLESGraphicsBackend : IIOSGraphicsBackend
    {
        private readonly EAGLContext context;
        private readonly IOSOpenGLESView view;
        private readonly GL gl;
        private readonly OpenGLESGraphicsDriver graphicsDriver;
        private readonly IOSOpenGLESFrameRenderer renderer;
        private bool defaultFramebufferDirty = true;
        private bool disposed;
        public IOSOpenGLESGraphicsBackend(IOSHost app, IOSInputSource inputSource, IOSNativeTextInputHandler textInputHandler)
        {
            context = new EAGLContext(EAGLRenderingAPI.OpenGLES2);
            if (!EAGLContext.SetCurrentContext(context))
            {
                context.Dispose();
                throw new GraphicsDeviceException("OpenGL ES failed to make its EAGL context current.");
            }

            try
            {
                view = new IOSOpenGLESView(CGRect.Empty, context, inputSource, textInputHandler)
                {
                    DrawableColorFormat = GLKViewDrawableColorFormat.RGBA8888,
                    DrawableStencilFormat = GLKViewDrawableStencilFormat.FormatNone,
                    DrawableMultisample = GLKViewDrawableMultisample.None,
                    EnableSetNeedsDisplay = false,
                    MultipleTouchEnabled = true
                };
                gl = GL.GetApi(GetOpenGLESProcAddress);
                graphicsDriver = new OpenGLESGraphicsDriver(app, gl);
                view.DrawableDepthFormat = graphicsDriver.SupportsDepth24 ? GLKViewDrawableDepthFormat.Format24 : GLKViewDrawableDepthFormat.Format16;
                renderer = new IOSOpenGLESFrameRenderer(app);
                view.Delegate = renderer;
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, () =>
                {
                    DisposalBatch cleanup = new();
                    cleanup.Dispose(renderer);
                    cleanup.Dispose(graphicsDriver);
                    cleanup.Dispose(gl);
                    cleanup.Dispose(view);
                    cleanup.Run(() => EAGLContext.SetCurrentContext(null!));
                    cleanup.Dispose(context);
                    cleanup.ThrowIfFailed();
                });
            }
        }

        public string Name => "OpenGL ES 2.0";
        public UIView View => view;
        public CGSize DrawableSize => new(view.DrawableWidth, view.DrawableHeight);
        public bool TimingStatsEnabled => false;
        public IGraphicsDriver GraphicsDriver => graphicsDriver;


        public void DrawFrame()
        {
            view.Display();
        }

        public void MakeCurrent()
        {
            if (!EAGLContext.SetCurrentContext(context))
            {
                throw new InvalidOperationException("Unable to restore the OpenGL ES context.");
            }
        }

        public void BeginFrame()
        {
            // GLKView makes its context current and binds its drawable framebuffer before invoking
            // the delegate. Only query the framebuffer when GLKView may have recreated it.
            if (defaultFramebufferDirty)
            {
                UpdateDefaultFramebuffer();
            }
        }

        public void Present()
        {
            graphicsDriver.Present();
        }

        public void OnDrawableSizeChanged()
        {
            defaultFramebufferDirty = true;
            graphicsDriver.OnDrawableSizeChanged();
        }

        public void SetActive(bool active)
        {
            if (active)
            {
                defaultFramebufferDirty = true;
            }
        }

        public void RecordCpuPhaseTimings(int tickCalls, double tickMilliseconds, double renderMilliseconds)
        {
        }

        public void SetSystemCursor(WindEngine.Input.MouseCursorType cursorType)
        {
            view.SetSystemCursor(cursorType);
        }

        public void SetCursorRgba(byte[] rgba, int width, int height, int hotSpotX, int hotSpotY)
        {
            view.SetCursorRgba(rgba, width, height, hotSpotX, hotSpotY);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            view.Delegate = null!;
            renderer.Dispose();
            if (EAGLContext.SetCurrentContext(context))
            {
                graphicsDriver.Dispose();
                gl.Dispose();
            }

            EAGLContext.SetCurrentContext(null!);
            context.Dispose();
        }

        private void UpdateDefaultFramebuffer()
        {
            gl.GetInteger(GLEnum.FramebufferBinding, out int framebuffer);
            graphicsDriver.DefaultFramebuffer = unchecked((uint)framebuffer);
            defaultFramebufferDirty = false;
        }

        private static nint GetOpenGLESProcAddress(string name)
        {
            nint address = Dlfcn.dlsym(Dlfcn.RTLD.Default, name);
            if (address == 0)
            {
                throw new EntryPointNotFoundException($"OpenGL ES entry point '{name}' is unavailable.");
            }

            return address;
        }
    }
#pragma warning restore CA1422
}
