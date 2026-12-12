using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.SDL
{
    using WindEngine;
    using System;

    public interface ISdlGraphicsBackend : IDisposable
    {
        string Name { get; }

        IGraphicsDriver GraphicsDriver { get; }

        void GetDrawableSize(out int width, out int height);
        void OnDrawableSizeChanged();
        void Present();
    }
}
