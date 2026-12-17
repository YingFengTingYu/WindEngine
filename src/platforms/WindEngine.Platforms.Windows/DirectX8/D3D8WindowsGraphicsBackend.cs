using WindEngine.Graphics.Direct3D8;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Platforms.Windows;

internal sealed class D3D8WindowsGraphicsBackend(WindowsHost host) : IWindowsGraphicsBackend
{
    private readonly D3D8GraphicsDriver driver = new(host);
    public string Name => "Direct3D8";
    public IGraphicsDriver GraphicsDriver => driver;
    public void OnClientSizeChanged() => driver.OnClientSizeChanged();
    public void Present() => driver.Present();
    public void Dispose() => driver.Dispose();
}
