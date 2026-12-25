using WindEngine.App;
using WindEngine.Platforms.macOS.Input;
using WindEngine.Graphics.Metal;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.macOS
{
    using AppKit;
    using CoreGraphics;
    using Metal;
    using MetalKit;
    using WindEngine;

    internal sealed class MacOSMetalGraphicsBackend : IMacOSGraphicsBackend, IMacPresentation
    {
        private readonly MacOSGameView view;
        private readonly MTKView metalView;
        private readonly MetalGraphicsDriver graphicsDriver;
        private readonly MetalFrameRenderer renderer;
        private bool disposed;
        public MacOSMetalGraphicsBackend(MacOSHost app, MacOSInputSource inputSource)
        {
            IMTLDevice device = MTLDevice.SystemDefault ?? throw new NotSupportedException("This Mac does not expose a Metal device.");
            CGRect frame = new(0, 0, 1280, 720);
            try
            {
                view = new MacOSGameView(frame, inputSource, app.TextInputHandler);
                metalView = new MTKView(view.Bounds, device)
                {
                    AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable,
                    AutoResizeDrawable = true,
                    ColorPixelFormat = MTLPixelFormat.BGRA8Unorm,
                    ClearColor = new MTLClearColor(0.04, 0.06, 0.08, 1.0),
                    Paused = true,
                    PreferredFramesPerSecond = app.PresentationFramesPerSecond
                };
                view.DrawableSizeProvider = () => metalView.DrawableSize;
                view.AddSubview(metalView);
                graphicsDriver = new MetalGraphicsDriver(app, (nint)device.Handle);
                renderer = new MetalFrameRenderer(app);
                metalView.Delegate = renderer;
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, () => DisposalBatch.DisposeAll(renderer, graphicsDriver, metalView, view));
            }
        }

        public void SetRate(int framesPerSecond) => metalView.PreferredFramesPerSecond = framesPerSecond;

        public PresentationSupport Configure(PresentMode mode)
        {
            if (metalView.Layer is not CoreAnimation.CAMetalLayer layer)
                return PresentationSupport.System("The Metal layer is unavailable.");
            layer.DisplaySyncEnabled = mode != PresentMode.Immediate;
            return PresentationSupport.Interval(layer.DisplaySyncEnabled);
        }

        public string Name => "Metal";
        public MacOSGameView View => view;
        public CGSize DrawableSize => metalView.DrawableSize;
        public bool Paused { get => metalView.Paused; set => metalView.Paused = value; }
        public bool TimingStatsEnabled => graphicsDriver.TimingStatsEnabled;
        public IGraphicsDriver GraphicsDriver => graphicsDriver;


        public void Start()
        {
            metalView.Paused = false;
        }

        public void BeginFrame()
        {
            graphicsDriver.BeginDrawableFrame((nint)metalView.Handle);
        }

        public void Present()
        {
            graphicsDriver.Present();
        }

        public void OnDrawableSizeChanged()
        {
            graphicsDriver.DrawableSizeWillChange();
        }

        public void RecordCpuPhaseTimings(int tickCalls, double tickMilliseconds, double renderMilliseconds)
        {
            graphicsDriver.RecordCpuPhaseTimings(tickCalls, tickMilliseconds, renderMilliseconds);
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
            metalView.Paused = true;
            metalView.Delegate = null!;
            renderer.Dispose();
            graphicsDriver.Dispose();
            metalView.Dispose();
            view.Dispose();
        }
    }
}
