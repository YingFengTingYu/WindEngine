using WindEngine.App;
using WindEngine.Platforms.macOS.Input;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.macOS
{
    using AppKit;
    using CoreGraphics;
    using Foundation;
    using ObjCRuntime;
    using WindEngine;
    using WindEngine.Graphics.OpenGL.Bindings;
    using GL = WindEngine.Graphics.OpenGL.Bindings.OpenGLApi;

#pragma warning disable CA1422
    internal sealed class MacOSOpenGLGraphicsBackend : IMacOSGraphicsBackend, IMacPresentation
    {
        private readonly MacOSHost app;
        private readonly MacOSGameView view;
        private readonly NSOpenGLPixelFormat pixelFormat;
        private readonly NSOpenGLContext context;
        private readonly GL gl;
        private readonly OpenGLGraphicsDriver graphicsDriver;
        private NSTimer frameTimer;
        private bool started;
        private bool paused;
        private bool disposed;
        public MacOSOpenGLGraphicsBackend(MacOSHost app, MacOSInputSource inputSource)
        {
            this.app = app ?? throw new ArgumentNullException(nameof(app));
            view = new MacOSGameView(new CGRect(0, 0, 1280, 720), inputSource, app.TextInputHandler)
            {
                WantsBestResolutionOpenGLSurface = true
            };
            try
            {
                pixelFormat = CreatePixelFormat();
                context = new NSOpenGLContext(pixelFormat, null)
                {
                    View = view,
                    SwapInterval = false
                };
                context.MakeCurrentContext();
                gl = GL.GetApi(GetOpenGLProcAddress);
                graphicsDriver = new OpenGLGraphicsDriver(app, gl);
                view.DrawableSizeChanged += OnViewDrawableSizeChanged;
                frameTimer = NSTimer.CreateRepeatingTimer(app.PresentationFrameInterval, OnFrameTimer);
                frameTimer.Tolerance = 0.001;
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, () =>
                {
                    DisposalBatch cleanup = new();
                    view.DrawableSizeChanged -= OnViewDrawableSizeChanged;
                    cleanup.Run(() => frameTimer?.Invalidate());
                    cleanup.Dispose(frameTimer);
                    cleanup.Dispose(graphicsDriver);
                    cleanup.Dispose(gl);
                    if (context != null)
                    {
                        cleanup.Run(NSOpenGLContext.ClearCurrentContext);
                        cleanup.Run(context.ClearDrawable);
                    }
                    cleanup.Dispose(context);
                    cleanup.Dispose(pixelFormat);
                    cleanup.Dispose(view);
                    cleanup.ThrowIfFailed();
                });
            }
        }

        public void SetRate(int framesPerSecond)
        {
            NSTimer replacement = NSTimer.CreateRepeatingTimer(TimeSpan.FromSeconds(1d / framesPerSecond), OnFrameTimer);
            replacement.Tolerance = 0.001;
            frameTimer.Invalidate();
            frameTimer.Dispose();
            frameTimer = replacement;
            if (started)
            {
                NSRunLoop.Main.AddTimer(frameTimer, NSRunLoopMode.Common);
                UpdateFrameTimerState();
            }
        }

        public PresentationSupport Configure(PresentMode mode)
        {
            context.MakeCurrentContext();
            context.SwapInterval = mode is not (PresentMode.PlatformDefault or PresentMode.Immediate);
            return PresentationSupport.Interval(context.SwapInterval);
        }

        public string Name => "OpenGL";
        public MacOSGameView View => view;
        public CGSize DrawableSize => view.DrawableSize;

        public bool Paused
        {
            get => paused;
            set
            {
                if (paused == value)
                {
                    return;
                }

                paused = value;
                UpdateFrameTimerState();
            }
        }

        public bool TimingStatsEnabled => false;
        public IGraphicsDriver GraphicsDriver => graphicsDriver;


        public void Start()
        {
            if (started)
            {
                return;
            }

            context.Update();
            NSRunLoop.Main.AddTimer(frameTimer, NSRunLoopMode.Common);
            started = true;
            UpdateFrameTimerState();
        }

        public void MakeCurrent() => context.MakeCurrentContext();

        public void BeginFrame()
        {
            context.MakeCurrentContext();
        }

        public void Present()
        {
            graphicsDriver.Present();
            context.FlushBuffer();
        }

        public void OnDrawableSizeChanged()
        {
            context.Update();
            graphicsDriver.OnDrawableSizeChanged();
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
            frameTimer.Invalidate();
            view.DrawableSizeChanged -= OnViewDrawableSizeChanged;
            context.MakeCurrentContext();
            graphicsDriver.Dispose();
            gl.Dispose();
            NSOpenGLContext.ClearCurrentContext();
            context.ClearDrawable();
            frameTimer.Dispose();
            context.Dispose();
            pixelFormat.Dispose();
            view.Dispose();
        }

        private static NSOpenGLPixelFormat CreatePixelFormat()
        {
            return new NSOpenGLPixelFormat([NSOpenGLPixelFormatAttribute.OpenGLProfile, NSOpenGLProfile.Version3_2Core, NSOpenGLPixelFormatAttribute.ColorSize, 24, NSOpenGLPixelFormatAttribute.AlphaSize, 8, NSOpenGLPixelFormatAttribute.DepthSize, 24, NSOpenGLPixelFormatAttribute.DoubleBuffer, NSOpenGLPixelFormatAttribute.Accelerated, NSOpenGLPixelFormatAttribute.NoRecovery]);
        }

        private static nint GetOpenGLProcAddress(string name)
        {
            nint address = Dlfcn.dlsym(Dlfcn.RTLD.Default, name);
            if (address == 0)
            {
                throw new EntryPointNotFoundException($"OpenGL entry point '{name}' is unavailable.");
            }

            return address;
        }

        private void OnFrameTimer(NSTimer timer)
        {
            if (!disposed && !paused)
            {
                app.DrawFrame();
            }
        }

        private void UpdateFrameTimerState()
        {
            if (!started)
            {
                return;
            }

            frameTimer.FireDate = paused ? NSDate.DistantFuture : NSDate.FromTimeIntervalSinceNow(app.PresentationFrameInterval.TotalSeconds);
        }

        private void OnViewDrawableSizeChanged(CGSize size)
        {
            if (!disposed)
            {
                app.OnDrawableSizeWillChange(size);
            }
        }
    }
#pragma warning restore CA1422
}
