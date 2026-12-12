using System;

namespace WindEngine.Graphics.Rendering
{
    /// <summary>
    /// Supplies the platform services required by a graphics driver.
    /// Window and graphics-context ownership remains in the platform frontend.
    /// </summary>
    public interface IGraphicsDriverHost
    {
        nint WindowHandle { get; }

        int BackBufferWidth { get; }

        int BackBufferHeight { get; }

        int DisplayWidth { get; }

        int DisplayHeight { get; }

        bool CanToggleFullScreen => false;
        bool IsFullScreen { get; }

        bool IsRenderThread { get; }

        bool VerticalSync => true;

        void InvokeOnRenderThread(Action action);
        T InvokeOnRenderThread<T>(Func<T> action);
        void SetPreferredWindowSize(int width, int height);
        void SetFullScreen(bool fullScreen);
        void ToggleFullScreen();
    }
}
