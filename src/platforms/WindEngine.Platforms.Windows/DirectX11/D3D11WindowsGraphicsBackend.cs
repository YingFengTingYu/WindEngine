using WindEngine.Graphics.Direct3D11;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Windows
{
    using WindEngine;
    using System;

    internal sealed class D3D11WindowsGraphicsBackend : IWindowsGraphicsBackend
    {
        private readonly D3D11GraphicsDriver graphicsDriver;
        public D3D11WindowsGraphicsBackend(WindowsHost app)
        {
            this.graphicsDriver = new D3D11GraphicsDriver(app, 0, useWarp: false, requestedLevel: null,
                preferFlipModel: app.Options.PreferDirect3D11FlipModel);
        }

        public string Name => "Direct3D11";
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
