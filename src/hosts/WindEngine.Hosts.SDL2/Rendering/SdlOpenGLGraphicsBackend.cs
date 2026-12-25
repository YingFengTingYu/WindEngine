using WindEngine.App;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Hosts.SDL2
{
    using WindEngine;
    using WindEngine.Graphics.OpenGL.Bindings;
    using GL = WindEngine.Graphics.OpenGL.Bindings.OpenGLApi;
    using System;

    internal unsafe sealed class SdlOpenGLGraphicsBackend : ISdlGraphicsBackend
    {
        private readonly SdlHost app;
        private void* context;
        private GL gl;
        private OpenGLGraphicsDriver graphicsDriver;
        private bool disposed;
        private readonly bool embedded;
        public SdlOpenGLGraphicsBackend(SdlHost app, bool embedded = false)
        {
            this.app = app ?? throw new ArgumentNullException(nameof(app));
            this.embedded = embedded;
            ConfigureContextAttributes();
            try
            {
                if (embedded)
                    CreatePreferredContext([(3, 1), (3, 0), (2, 0), (1, 1), (1, 0)]);
                else
                    CreatePreferredContext([(4, 3), (4, 2), (3, 2), (2, 1), (1, 1)]);

                if (SdlNative.GlMakeCurrent(app.Window, context) != 0)
                {
                    throw new GraphicsDeviceException("OpenGL make-current failed: " + app.GetSdlError());
                }

                Configure(PresentMode.PlatformDefault);
                GetDrawableSize(out int width, out int height);
                app.SetDrawableSize(width, height);
                gl = GL.GetApi(app.GetOpenGLProcAddress);
                graphicsDriver = embedded ? new OpenGLESGraphicsDriver(app, gl) : new OpenGLGraphicsDriver(app, gl);
            }
            catch
            {
                DisposeNativeResources();
                throw;
            }
        }

        public string Name => embedded ? "OpenGLES" : "OpenGL";
        public IGraphicsDriver GraphicsDriver => graphicsDriver;


        internal PresentationSupport Configure(PresentMode mode)
        {
            MakeCurrent();
            int interval = mode switch
            {
                PresentMode.PlatformDefault => app.VerticalSync ? 1 : 0,
                PresentMode.Immediate => 0,
                PresentMode.Adaptive => -1,
                _ => 1
            };
            bool accepted = SdlNative.GlSetSwapInterval(interval) == 0;
            if (!accepted && interval == -1) accepted = SdlNative.GlSetSwapInterval(1) == 0;
            if (!accepted)
            {
                // GLX without swap control also reads back zero. It proves neither Immediate nor tearing.
                string reason = "SDL_GL_SetSwapInterval: " + app.GetSdlError();
                return new(PresentMode.PlatformDefault, PresentModes.None,
                    app.IsX11 ? PresentationControl.Unknown : PresentationControl.Rejected, Reason: reason);
            }
            var actual = SdlNative.GlGetSwapInterval();
            var modes = PresentModes.Synced | PresentModes.Immediate;
            if (actual == -1) modes |= PresentModes.Adaptive;
            return PresentationSupport.Selected(actual == 0 ? PresentMode.Immediate :
                actual < 0 ? PresentMode.Adaptive : PresentMode.Synced, modes);
        }

        public void GetDrawableSize(out int width, out int height)
        {
            width = 0;
            height = 0;
            if (app.Window != null)
            {
                SdlNative.GlGetDrawableSize(app.Window, out width, out height);
            }
        }

        public void OnDrawableSizeChanged()
        {
            MakeCurrent();
            graphicsDriver.OnDrawableSizeChanged();
        }

        public void Present()
        {
            MakeCurrent();
            graphicsDriver.Present();
            SdlNative.GlSwapWindow(app.Window);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            if (context != null && app.Window != null)
            {
                _ = SdlNative.GlMakeCurrent(app.Window, context);
            }

            graphicsDriver?.Dispose();
            graphicsDriver = null;
            DisposeNativeResources();
        }

        private void CreateWindowContext()
        {
            app.CreateGraphicsWindow(SdlWindowFlags.OpenGL);
            context = SdlNative.GlCreateContext(app.Window);
            if (context == null) throw new GraphicsDeviceException("OpenGL context creation failed: " + app.GetSdlError());
        }

        private void CreatePreferredContext(ReadOnlySpan<(int Major, int Minor)> versions)
        {
            for (int i = 0; i < versions.Length; i++)
            {
                var (major, minor) = versions[i];
                try
                {
                    if (!embedded && major < 3) SetAttribute(SdlGlAttribute.ContextProfileMask, 0);
                    if (major == 1)
                    {
                        SetAttribute(SdlGlAttribute.DepthSize, 0);
                        SetAttribute(SdlGlAttribute.RedSize, 5);
                        SetAttribute(SdlGlAttribute.GreenSize, 6);
                        SetAttribute(SdlGlAttribute.BlueSize, 5);
                        SetAttribute(SdlGlAttribute.AlphaSize, 0);
                    }
                    SetAttribute(SdlGlAttribute.ContextMajorVersion, major);
                    SetAttribute(SdlGlAttribute.ContextMinorVersion, minor);
                    CreateWindowContext();
                    return;
                }
                catch (GraphicsDeviceException) when (i + 1 < versions.Length)
                {
                    app.DestroyGraphicsWindow();
                }
            }
        }

        private void ConfigureContextAttributes()
        {
            SetAttribute(SdlGlAttribute.ContextProfileMask, (int)(embedded ? SdlGlProfile.ES : SdlGlProfile.Core));
            SetAttribute(SdlGlAttribute.DoubleBuffer, 1);
            SetAttribute(SdlGlAttribute.RedSize, 8);
            SetAttribute(SdlGlAttribute.GreenSize, 8);
            SetAttribute(SdlGlAttribute.BlueSize, 8);
            SetAttribute(SdlGlAttribute.AlphaSize, 8);
            SetAttribute(SdlGlAttribute.DepthSize, 24);
            SetAttribute(SdlGlAttribute.StencilSize, 0);
            SetAttribute(SdlGlAttribute.AcceleratedVisual, 1);
        }

        private void SetAttribute(SdlGlAttribute attribute, int value)
        {
            if (SdlNative.GlSetAttribute(attribute, value) != 0)
            {
                throw new GraphicsDeviceException($"SDL could not configure OpenGL attribute {attribute}: {app.GetSdlError()}");
            }
        }

        private void MakeCurrent()
        {
            if (disposed || context == null || app.Window == null)
            {
                throw new ObjectDisposedException(nameof(SdlOpenGLGraphicsBackend));
            }

            if (SdlNative.GlMakeCurrent(app.Window, context) != 0)
            {
                throw new GraphicsDeviceException("OpenGL make-current failed: " + app.GetSdlError());
            }
        }

        private void DisposeNativeResources()
        {
            gl?.Dispose();
            gl = null;
            if (context != null)
            {
                SdlNative.GlDeleteContext(context);
                context = null;
            }
        }
    }
}
