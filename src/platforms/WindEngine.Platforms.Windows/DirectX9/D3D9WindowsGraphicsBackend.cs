using WindEngine.Graphics.Direct3D9;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Windows
{
    using WindEngine;
    using System;

    internal sealed class D3D9WindowsGraphicsBackend : IWindowsGraphicsBackend
    {
        private readonly D3D9GraphicsDriver graphicsDriver;
        public D3D9WindowsGraphicsBackend(WindowsHost app)
        {
            this.graphicsDriver = new D3D9GraphicsDriver(app);
        }

        public string Name => "Direct3D9";
        public IGraphicsDriver GraphicsDriver => this.graphicsDriver;


        public void OnClientSizeChanged()
        {
            this.graphicsDriver.OnClientSizeChanged();
        }

        public void Present()
        {
            this.graphicsDriver.Present();
        }

        public void Dispose()
        {
            this.graphicsDriver.Dispose();
        }
    }
}
