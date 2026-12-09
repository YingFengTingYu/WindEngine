namespace WindEngine.Platforms.SDL
{
    using WindEngine;
    using WindEngine.OpenGLBindings;
    using GL = WindEngine.OpenGLBindings.OpenGLApi;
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
                try { CreateWindowContext(); }
                catch (InvalidOperationException) when (embedded)
                {
                    app.DestroyGraphicsWindow();
                    SetAttribute(SdlGlAttribute.ContextMajorVersion, 2);
                    CreateWindowContext();
                }

                if (SdlNative.GlMakeCurrent(app.Window, context) != 0)
                {
                    throw new InvalidOperationException("OpenGL make-current failed: " + app.GetSdlError());
                }

                _ = SdlNative.GlSetSwapInterval(app.VerticalSync ? 1 : 0);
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
            if (context == null) throw new InvalidOperationException("OpenGL context creation failed: " + app.GetSdlError());
        }

        private void ConfigureContextAttributes()
        {
            SetAttribute(SdlGlAttribute.ContextProfileMask, (int)(embedded ? SdlGlProfile.ES : SdlGlProfile.Core));
            SetAttribute(SdlGlAttribute.ContextMajorVersion, 3);
            SetAttribute(SdlGlAttribute.ContextMinorVersion, embedded ? 0 : 2);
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
                throw new InvalidOperationException($"SDL could not configure OpenGL attribute {attribute}: {app.GetSdlError()}");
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
                throw new InvalidOperationException("OpenGL make-current failed: " + app.GetSdlError());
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
