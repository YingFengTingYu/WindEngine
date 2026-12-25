using WindEngine.Graphics.Metal;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.tvOS
{
    using CoreGraphics;
    using Metal;
    using MetalKit;
    using WindEngine;
    using UIKit;

    internal sealed class TVOSMetalGraphicsBackend : ITVOSGraphicsBackend
    {
        private readonly MTKView view;
        private readonly MetalGraphicsDriver graphicsDriver;
        private readonly TVOSMetalFrameRenderer renderer;
        private bool disposed;
        public TVOSMetalGraphicsBackend(TVOSHost app)
        {
            IMTLDevice device = MTLDevice.SystemDefault ?? throw new NotSupportedException("This tvOS device does not expose a Metal device.");
            try
            {
                view = new MTKView(CGRect.Empty, device)
                {
                    AutoResizeDrawable = true,
                    ColorPixelFormat = MTLPixelFormat.BGRA8Unorm,
                    ClearColor = new MTLClearColor(0.04, 0.06, 0.08, 1.0),
                    FramebufferOnly = true,
                    // TVOSHost owns the CADisplayLink and calls Draw() explicitly.
                    Paused = true,
                    UserInteractionEnabled = true
                };
                graphicsDriver = new MetalGraphicsDriver(app, (nint)device.Handle, MetalPlatform.TvOS, ObjCRuntime.Runtime.Arch == ObjCRuntime.Arch.SIMULATOR);
                renderer = new TVOSMetalFrameRenderer(app);
                view.Delegate = renderer;
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, () => DisposalBatch.DisposeAll(renderer, graphicsDriver, view));
            }
        }

        public string Name => "Metal";
        public UIView View => view;
        public CGSize DrawableSize => view.DrawableSize;
        public bool TimingStatsEnabled => graphicsDriver.TimingStatsEnabled;
        public IGraphicsDriver GraphicsDriver => graphicsDriver;


        public void DrawFrame()
        {
            view.Draw();
        }

        public void BeginFrame()
        {
            graphicsDriver.BeginDrawableFrame((nint)view.Handle);
        }

        public void Present()
        {
            graphicsDriver.Present();
        }

        public void OnDrawableSizeChanged()
        {
            graphicsDriver.DrawableSizeWillChange();
        }

        public void SetActive(bool active)
        {
        }

        public void RecordCpuPhaseTimings(int tickCalls, double tickMilliseconds, double renderMilliseconds)
        {
            graphicsDriver.RecordCpuPhaseTimings(tickCalls, tickMilliseconds, renderMilliseconds);
        }

        public void SetSystemCursor(WindEngine.Input.MouseCursorType cursorType)
        {
        }

        public void SetCursorRgba(byte[] rgba, int width, int height, int hotSpotX, int hotSpotY)
        {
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
            graphicsDriver.Dispose();
            view.Dispose();
        }
    }
}
