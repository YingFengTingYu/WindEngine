using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.macOS
{
    using CoreGraphics;
    using WindEngine;

    internal interface IMacPresentation
    {
        App.PresentationSupport Configure(App.PresentMode mode);
        void SetRate(int framesPerSecond);
    }

    public interface IMacOSGraphicsBackend : IDisposable
    {
        string Name { get; }

        MacOSGameView View { get; }

        CGSize DrawableSize { get; }

        bool Paused { get; set; }

        bool TimingStatsEnabled { get; }

        IGraphicsDriver GraphicsDriver { get; }

        void Start();
        /// <summary>Restores thread-local graphics state without starting a frame.</summary>
        void MakeCurrent() { }
        void BeginFrame();
        void Present();
        void OnDrawableSizeChanged();
        void RecordCpuPhaseTimings(int tickCalls, double tickMilliseconds, double renderMilliseconds);
        void SetSystemCursor(WindEngine.Input.MouseCursorType cursorType);
        void SetCursorRgba(byte[] rgba, int width, int height, int hotSpotX, int hotSpotY);
    }
}
