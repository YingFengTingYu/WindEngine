using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.MacCatalyst
{
    using CoreGraphics;
    using WindEngine;
    using UIKit;

    public interface IMacCatalystGraphicsBackend : IDisposable
    {
        string Name { get; }

        UIView View { get; }

        CGSize DrawableSize { get; }

        bool TimingStatsEnabled { get; }

        IGraphicsDriver GraphicsDriver { get; }

        void DrawFrame();
        /// <summary>Restores thread-local graphics state without starting a frame.</summary>
        void MakeCurrent() { }
        void BeginFrame();
        void Present();
        void OnDrawableSizeChanged();
        void SetActive(bool active);
        void RecordCpuPhaseTimings(int tickCalls, double tickMilliseconds, double renderMilliseconds);
        void SetSystemCursor(WindEngine.Input.MouseCursorType cursorType);
        void SetCursorRgba(byte[] rgba, int width, int height, int hotSpotX, int hotSpotY);
    }
}
