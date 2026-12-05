namespace WindEngine.Platforms.SDL
{
    using WindEngine;
    using WindEngine.OpenGLBindings;
    using GL = WindEngine.OpenGLBindings.OpenGLApi;
    using Silk.NET.SDL;
    using System;

    internal unsafe sealed class SdlOpenGLGraphicsBackend : ISdlGraphicsBackend
    {
        private readonly SdlHost app;
        private readonly Sdl sdl;
        private void* context;
        private GL gl;
        private OpenGLGraphicsDriver graphicsDriver;
        private bool disposed;
        private readonly bool embedded;
        public SdlOpenGLGraphicsBackend(SdlHost app, bool embedded = false)
        {
            this.app = app ?? throw new ArgumentNullException(nameof(app));
            this.embedded = embedded;
            sdl = app.Sdl;
            ConfigureContextAttributes();
            try
            {
                try { CreateWindowContext(); }
                catch (InvalidOperationException) when (embedded)
                {
                    app.DestroyGraphicsWindow();
                    SetAttribute(GLattr.ContextMajorVersion, 2);
                    CreateWindowContext();
                }

                if (sdl.GLMakeCurrent(app.Window, context) != 0)
                {
                    throw new InvalidOperationException("OpenGL make-current failed: " + app.GetSdlError());
                }

                _ = sdl.GLSetSwapInterval(app.VerticalSync ? 1 : 0);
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
                sdl.GLGetDrawableSize(app.Window, ref width, ref height);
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
            sdl.GLSwapWindow(app.Window);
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
                _ = sdl.GLMakeCurrent(app.Window, context);
            }

            graphicsDriver?.Dispose();
            graphicsDriver = null;
            DisposeNativeResources();
        }

        private void CreateWindowContext()
        {
            app.CreateGraphicsWindow(WindowFlags.Opengl);
            context = sdl.GLCreateContext(app.Window);
            if (context == null) throw new InvalidOperationException("OpenGL context creation failed: " + app.GetSdlError());
        }

        private void ConfigureContextAttributes()
        {
            SetAttribute(GLattr.ContextProfileMask, (int)(embedded ? GLprofile.ES : GLprofile.Core));
            SetAttribute(GLattr.ContextMajorVersion, 3);
            SetAttribute(GLattr.ContextMinorVersion, embedded ? 0 : 2);
            SetAttribute(GLattr.Doublebuffer, 1);
            SetAttribute(GLattr.RedSize, 8);
            SetAttribute(GLattr.GreenSize, 8);
            SetAttribute(GLattr.BlueSize, 8);
            SetAttribute(GLattr.AlphaSize, 8);
            SetAttribute(GLattr.DepthSize, 24);
            SetAttribute(GLattr.StencilSize, 0);
            SetAttribute(GLattr.AcceleratedVisual, 1);
        }

        private void SetAttribute(GLattr attribute, int value)
        {
            if (sdl.GLSetAttribute(attribute, value) != 0)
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

            if (sdl.GLMakeCurrent(app.Window, context) != 0)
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
                sdl.GLDeleteContext(context);
                context = null;
            }
        }
    }
}
