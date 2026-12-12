using WindEngine.Graphics.Direct3D12;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Windows
{
    using WindEngine;
    using System;

    internal sealed class D3D12WindowsGraphicsBackend : IWindowsGraphicsBackend
    {
        private readonly D3D12GraphicsDriver graphicsDriver;
        public D3D12WindowsGraphicsBackend(WindowsHost app)
        {
            this.graphicsDriver = new D3D12GraphicsDriver(app);
        }

        public string Name => "Direct3D12";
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
