using WindEngine.Graphics.Direct3D10;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Windows
{
    using WindEngine;
    using System;

    internal sealed class D3D10WindowsGraphicsBackend : IWindowsGraphicsBackend
    {
        private readonly D3D10GraphicsDriver graphicsDriver;
        public D3D10WindowsGraphicsBackend(WindowsHost app)
        {
            this.graphicsDriver = new D3D10GraphicsDriver(app);
        }

        public string Name => "Direct3D10";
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
