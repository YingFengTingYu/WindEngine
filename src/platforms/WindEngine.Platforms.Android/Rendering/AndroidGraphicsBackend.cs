using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Vulkan;
using WindEngine.Platforms.Android;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Android
{
    internal sealed class AndroidGraphicsBackend : IAndroidGraphicsBackend
    {
        private readonly AndroidNativeEglContext eglContext;
        private nint vulkanLoaderHandle;
        private bool disposed;
        private AndroidGraphicsBackend(GraphicsBackend backend, AndroidNativeEglContext eglContext, IGraphicsDriver graphicsDriver, nint vulkanLoaderHandle = 0)
        {
            Backend = backend;
            this.eglContext = eglContext;
            GraphicsDriver = graphicsDriver;
            this.vulkanLoaderHandle = vulkanLoaderHandle;
        }

        public GraphicsBackend Backend { get; }
        public string Name => Backend == GraphicsBackend.Vulkan ? "Vulkan" : "OpenGL ES";
        public IGraphicsDriver GraphicsDriver { get; }
        public bool HasSurface => GraphicsDriver is VulkanGraphicsDriver vulkanGraphicsDriver ? vulkanGraphicsDriver.HasSurface : eglContext.HasSurface;

        public static AndroidGraphicsBackend Create(GraphicsBackend backend, IGraphicsDriverHost host, nint nativeWindow)
        {
            if (backend == GraphicsBackend.Vulkan)
            {
                return CreateVulkan(host, nativeWindow);
            }

            if (backend != GraphicsBackend.OpenGLES)
            {
                throw new ArgumentOutOfRangeException(nameof(backend), backend, "Unsupported Android graphics backend.");
            }

            // Rebuild only the EGL context. Retrying the entire selection could launch Vulkan twice.
            AndroidNativeEglContext eglContext;
            try
            {
                eglContext = AndroidNativeEglContext.Create(nativeWindow);
            }
            catch (AndroidEglException error) when (error.RequiresContextRebuild)
            {
                AndroidLog.Error("WindEngine", $"Rebuilding the EGL context once after startup failure: {error.Message}");
                eglContext = AndroidNativeEglContext.Create(nativeWindow);
            }

            try
            {
                OpenGLESGraphicsDriver graphicsDriver = new(host, eglContext.Gl);
                return new AndroidGraphicsBackend(backend, eglContext, graphicsDriver);
            }
            catch
            {
                eglContext.Dispose();
                throw;
            }
        }


        public void AttachWindowSurface(nint nativeWindow)
        {
            if (GraphicsDriver is VulkanGraphicsDriver vulkanGraphicsDriver)
            {
                vulkanGraphicsDriver.AttachSurface(new AndroidVulkanPlatformSurface(nativeWindow));
            }
            else
            {
                eglContext.AttachWindowSurface(nativeWindow);
            }
        }

        public void DestroySurface()
        {
            if (GraphicsDriver is VulkanGraphicsDriver vulkanGraphicsDriver)
            {
                vulkanGraphicsDriver.DetachSurface();
            }
            else
            {
                eglContext.DestroySurface();
            }
        }

        public void MakeCurrent()
        {
            eglContext?.MakeCurrent();
        }

        public void OnDrawableSizeChanged()
        {
            if (GraphicsDriver is VulkanGraphicsDriver vulkanGraphicsDriver)
            {
                vulkanGraphicsDriver.OnClientSizeChanged();
            }
            else
            {
                ((OpenGLESGraphicsDriver)GraphicsDriver).OnDrawableSizeChanged();
            }
        }

        public void Flush()
        {
            if (GraphicsDriver is VulkanGraphicsDriver vulkanGraphicsDriver)
            {
                vulkanGraphicsDriver.Present();
            }
            else
            {
                ((OpenGLESGraphicsDriver)GraphicsDriver).Present();
            }
        }

        public void SwapBuffers()
        {
            eglContext?.SwapBuffers();
        }

        public void PresentBootstrapFrame()
        {
            eglContext?.PresentBootstrapFrame();
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            try
            {
                GraphicsDriver.Dispose();
            }
            finally
            {
                eglContext?.Dispose();
                if (vulkanLoaderHandle != 0)
                {
                    NativeLibrary.Free(vulkanLoaderHandle);
                    vulkanLoaderHandle = 0;
                }
            }
        }

        private static AndroidGraphicsBackend CreateVulkan(IGraphicsDriverHost host, nint nativeWindow)
        {
            nint loaderHandle = AndroidVulkanSupport.Load();
            try
            {
                VulkanGraphicsDriver graphicsDriver = new(host, loaderHandle, new AndroidVulkanPlatformSurface(nativeWindow), maxFramesInFlight: 2, preferRgbaSwapchainFormat: true);
                return new AndroidGraphicsBackend(GraphicsBackend.Vulkan, null, graphicsDriver, loaderHandle);
            }
            catch
            {
                NativeLibrary.Free(loaderHandle);
                throw;
            }
        }
    }
}
