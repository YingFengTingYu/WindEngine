using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Windows
{
    using WindEngine;
    using System;

    public interface IWindowsGraphicsBackend : IDisposable
    {
        string Name { get; }

        IGraphicsDriver GraphicsDriver { get; }

        bool RefreshDuringInteractiveResize => false;

        bool RequiresCompositedFullscreen => false;

        void OnClientSizeChanged();
        void Present();
    }
}
