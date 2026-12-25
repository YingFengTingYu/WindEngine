using WindEngine.Platforms.MacCatalyst.Input;
using WindEngine.Graphics.Metal;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.MacCatalyst
{
    using CoreGraphics;
    using Metal;
    using MetalKit;
    using WindEngine;
    using UIKit;

    internal sealed class MacCatalystMetalGraphicsBackend : IMacCatalystGraphicsBackend
    {
        private readonly MacCatalystMetalView view;
        private readonly MetalGraphicsDriver graphicsDriver;
        private readonly MacCatalystMetalFrameRenderer renderer;
        private bool disposed;
        public MacCatalystMetalGraphicsBackend(MacCatalystHost app, MacCatalystInputSource inputSource, MacCatalystNativeTextInputHandler textInputHandler)
        {
            IMTLDevice device = MTLDevice.SystemDefault ?? throw new NotSupportedException("This Mac Catalyst device does not expose a Metal device.");
            try
            {
                view = new MacCatalystMetalView(CGRect.Empty, device, inputSource, textInputHandler)
                {
                    AutoResizeDrawable = true,
                    ColorPixelFormat = MTLPixelFormat.BGRA8Unorm,
                    ClearColor = new MTLClearColor(0.04, 0.06, 0.08, 1.0),
                    FramebufferOnly = true,
                    // MacCatalystHost owns the CADisplayLink and calls Draw() explicitly.
                    Paused = true,
                    MultipleTouchEnabled = true
                };
                graphicsDriver = new MetalGraphicsDriver(app, (nint)device.Handle, MetalPlatform.MacCatalyst);
                renderer = new MacCatalystMetalFrameRenderer(app);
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
            graphicsDriver.Dispose();
        }
    }
}
