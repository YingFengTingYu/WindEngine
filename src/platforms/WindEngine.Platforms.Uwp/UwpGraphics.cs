using WindEngine.Graphics.Direct3D11;
using WindEngine.Graphics.Direct3D12;
using WindEngine.Graphics.Rendering;
using WindEngine;
using System.Runtime.InteropServices;
using Windows.UI.Core;
using WinRT;

namespace WindEngine.Platforms.Uwp
{
    public sealed class UwpGraphics(string name, IGraphicsDriver driver, Action resize, Action present, Action dispose) : IDisposable
    {
        public string Name { get; } = name;
        public IGraphicsDriver Driver { get; } = driver;

        public void Resize() => resize();
        public void Present() => present();
        public void Dispose() => dispose();
        internal static UwpGraphics CreateD3D11(IGraphicsDriverHost host, nint coreWindow, bool useWarp)
        {
            D3D11GraphicsDriver driver = new(host, coreWindow, useWarp);
            return new UwpGraphics(useWarp ? "Direct3D 11 WARP" : "Direct3D 11", driver, driver.OnClientSizeChanged, driver.Present, driver.Dispose);
        }

        internal static UwpGraphics CreateD3D12(IGraphicsDriverHost host, nint coreWindow)
        {
            D3D12GraphicsDriver driver = new(host, coreWindow);
            return new UwpGraphics("Direct3D 12", driver, driver.OnClientSizeChanged, driver.Present, driver.Dispose);
        }
    }
}
