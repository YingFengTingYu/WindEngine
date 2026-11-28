namespace WindEngine.Platforms.SDL
{
    using WindEngine;
    using Silk.NET.SDL;
    using System;
    using System.Runtime.InteropServices;

    internal unsafe sealed class SdlVulkanGraphicsBackend : ISdlGraphicsBackend
    {
        private readonly SdlHost app;
        private readonly Sdl sdl;
        private VulkanGraphicsDriver graphicsDriver;
        private nint loaderHandle;
        private bool sdlLoaderLoaded;
        private bool disposed;
        public SdlVulkanGraphicsBackend(SdlHost app)
        {
            this.app = app ?? throw new ArgumentNullException(nameof(app));
            sdl = app.Sdl;
            try
            {
                loaderHandle = SdlVulkanSupport.Load(out string libraryName);
                if (sdl.VulkanLoadLibrary(libraryName) != 0)
                {
                    throw new InvalidOperationException($"SDL could not load the Vulkan library '{libraryName}': {app.GetSdlError()}");
                }

                sdlLoaderLoaded = true;
                app.CreateGraphicsWindow(WindowFlags.Vulkan);
                GetDrawableSize(out int width, out int height);
                app.SetDrawableSize(width, height);
                graphicsDriver = new VulkanGraphicsDriver(app, loaderHandle, new SdlVulkanPlatformSurface(sdl, app.Window));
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
                sdl.VulkanGetDrawableSize(app.Window, ref width, ref height);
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
                sdl.VulkanUnloadLibrary();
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
