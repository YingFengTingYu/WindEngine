using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Vulkan;
namespace WindEngine.Platforms.SDL
{
    using WindEngine;
    using System;
    using System.Runtime.InteropServices;

    internal unsafe sealed class SdlVulkanGraphicsBackend : ISdlGraphicsBackend
    {
        private readonly SdlHost app;
        private VulkanGraphicsDriver graphicsDriver;
        private nint loaderHandle;
        private bool sdlLoaderLoaded;
        private bool disposed;
        public SdlVulkanGraphicsBackend(SdlHost app)
        {
            this.app = app ?? throw new ArgumentNullException(nameof(app));
            try
            {
                loaderHandle = SdlVulkanSupport.Load(out string libraryName);
                if (SdlNative.VulkanLoadLibrary(libraryName) != 0)
                {
                    throw new InvalidOperationException($"SDL could not load the Vulkan library '{libraryName}': {app.GetSdlError()}");
                }

                sdlLoaderLoaded = true;
                app.CreateGraphicsWindow(SdlWindowFlags.Vulkan);
                GetDrawableSize(out int width, out int height);
                app.SetDrawableSize(width, height);
                graphicsDriver = new VulkanGraphicsDriver(app, loaderHandle, new SdlVulkanPlatformSurface(app.Window));
            }
            catch
            {
                DisposeNativeResources();
                throw;
            }
        }

        public string Name => "Vulkan";
        public IGraphicsDriver GraphicsDriver => graphicsDriver;


        public void GetDrawableSize(out int width, out int height)
        {
            width = 0;
            height = 0;
            if (app.Window != null)
            {
                SdlNative.VulkanGetDrawableSize(app.Window, out width, out height);
            }
        }

        public void OnDrawableSizeChanged()
        {
            graphicsDriver.OnClientSizeChanged();
        }

        public void Present()
        {
            graphicsDriver.Present();
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            graphicsDriver?.Dispose();
            graphicsDriver = null;
            app.DestroyGraphicsWindow();
            DisposeNativeResources();
        }

        private void DisposeNativeResources()
        {
            app.DestroyGraphicsWindow();
            if (sdlLoaderLoaded)
            {
                SdlNative.VulkanUnloadLibrary();
                sdlLoaderLoaded = false;
            }

            if (loaderHandle != 0)
            {
                NativeLibrary.Free(loaderHandle);
                loaderHandle = 0;
            }
        }
    }
}
