using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Vulkan;
namespace WindEngine.Platforms.Windows
{
    using WindEngine;
    using System;
    using System.Runtime.InteropServices;

    internal sealed class VulkanWindowsGraphicsBackend : IWindowsGraphicsBackend
    {
        private readonly VulkanGraphicsDriver graphicsDriver;
        private readonly WindowsHost app;
        private nint loaderHandle;
        public VulkanWindowsGraphicsBackend(WindowsHost app)
        {
            this.app = app;
            this.loaderHandle = VulkanSupport.Load();
            try
            {
                this.graphicsDriver = new VulkanGraphicsDriver(app, this.loaderHandle, new Win32VulkanPlatformSurface(app.WindowHandle));
            }
            catch
            {
                NativeLibrary.Free(this.loaderHandle);
                this.loaderHandle = 0;
                throw;
            }
        }

        public string Name => "Vulkan";
        public IGraphicsDriver GraphicsDriver => this.graphicsDriver;
        public bool RefreshDuringInteractiveResize => true;
        public bool RequiresCompositedFullscreen => true;


        public void OnClientSizeChanged()
        {
            this.graphicsDriver.OnClientSizeChanged(this.app.ScreenFramebufferExtraWidth, this.app.ScreenFramebufferExtraHeight);
        }

        public void Present()
        {
            this.graphicsDriver.Present();
        }

        public void Dispose()
        {
            try
            {
                this.graphicsDriver.Dispose();
            }
            finally
            {
                if (this.loaderHandle != 0)
                {
                    NativeLibrary.Free(this.loaderHandle);
                    this.loaderHandle = 0;
                }
            }
        }
    }
}
