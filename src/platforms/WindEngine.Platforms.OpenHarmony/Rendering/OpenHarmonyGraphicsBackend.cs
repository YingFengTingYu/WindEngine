using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Vulkan;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using OpenGLApi = WindEngine.Graphics.OpenGL.Bindings.OpenGLApi;
using OpenGLESApi = WindEngine.Graphics.OpenGL.Bindings.OpenGLApi;

namespace WindEngine.Platforms.OpenHarmony
{
    public sealed class OpenHarmonyGraphicsBackend : IOpenHarmonyGraphicsBackend
    {
        private readonly OpenHarmonyEglContext eglContext;
        private readonly IDisposable graphicsApi;
        private nint vulkanLoaderHandle;
        private bool disposed;
        private OpenHarmonyGraphicsBackend(GraphicsBackend backend, OpenHarmonyEglContext eglContext, IDisposable graphicsApi, IGraphicsDriver graphicsDriver, nint vulkanLoaderHandle = 0)
        {
            Backend = backend;
            this.eglContext = eglContext;
            this.graphicsApi = graphicsApi;
            GraphicsDriver = graphicsDriver;
            this.vulkanLoaderHandle = vulkanLoaderHandle;
        }

        public GraphicsBackend Backend { get; }
        public string Name => Backend switch
        {
            GraphicsBackend.Vulkan => "Vulkan",
            GraphicsBackend.OpenGLES => "OpenGL ES",
            _ => "OpenGL"
        };
        public IGraphicsDriver GraphicsDriver { get; }
        public bool HasSurface => GraphicsDriver is VulkanGraphicsDriver vulkanGraphicsDriver ? vulkanGraphicsDriver.HasSurface : eglContext.HasSurface;

        public static OpenHarmonyGraphicsBackend Create(GraphicsBackend backend, IGraphicsDriverHost host, nint nativeWindow)
        {
            if (backend == GraphicsBackend.Vulkan)
            {
                return CreateVulkan(host, nativeWindow);
            }

            OpenHarmonyEglContext eglContext = OpenHarmonyEglContext.Create(nativeWindow, backend);
            IDisposable graphicsApi = null;
            try
            {
                IGraphicsDriver graphicsDriver;
                if (backend == GraphicsBackend.OpenGLES)
                {
                    OpenGLESApi gl = OpenGLESApi.GetApi(eglContext.GetProcAddress);
                    graphicsApi = gl;
                    graphicsDriver = new OpenGLESGraphicsDriver(host, gl);
                }
                else if (backend == GraphicsBackend.OpenGL)
                {
                    OpenGLApi gl = OpenGLApi.GetApi(eglContext.GetProcAddress);
                    graphicsApi = gl;
                    graphicsDriver = new OpenGLGraphicsDriver(host, gl);
                }
                else
                {
                    throw new ArgumentOutOfRangeException(nameof(backend), backend, "Unsupported graphics backend.");
                }

                return new OpenHarmonyGraphicsBackend(backend, eglContext, graphicsApi, graphicsDriver);
            }
            catch
            {
                graphicsApi?.Dispose();
                eglContext.Dispose();
                throw;
            }
        }

        private static OpenHarmonyGraphicsBackend CreateVulkan(IGraphicsDriverHost host, nint nativeWindow)
        {
            nint loaderHandle = OpenHarmonyVulkanSupport.Load();
            try
            {
                VulkanGraphicsDriver graphicsDriver = new(host, loaderHandle, new OpenHarmonyVulkanPlatformSurface(nativeWindow), maxFramesInFlight: 2, preferRgbaSwapchainFormat: true);
                return new OpenHarmonyGraphicsBackend(GraphicsBackend.Vulkan, null, null, graphicsDriver, loaderHandle);
            }
            catch
            {
                NativeLibrary.Free(loaderHandle);
                throw;
            }
        }


        public void AttachWindowSurface(nint nativeWindow)
        {
            if (GraphicsDriver is VulkanGraphicsDriver vulkanGraphicsDriver)
            {
                vulkanGraphicsDriver.AttachSurface(new OpenHarmonyVulkanPlatformSurface(nativeWindow));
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
            if (GraphicsDriver is OpenGLESGraphicsDriver openGLESGraphicsDriver)
            {
                openGLESGraphicsDriver.OnDrawableSizeChanged();
            }
            else if (GraphicsDriver is VulkanGraphicsDriver vulkanGraphicsDriver)
            {
                vulkanGraphicsDriver.OnClientSizeChanged();
            }
            else
            {
                ((OpenGLGraphicsDriver)GraphicsDriver).OnDrawableSizeChanged();
            }
        }

        public void Flush()
        {
            if (GraphicsDriver is OpenGLESGraphicsDriver openGLESGraphicsDriver)
            {
                openGLESGraphicsDriver.Present();
            }
            else if (GraphicsDriver is VulkanGraphicsDriver vulkanGraphicsDriver)
            {
                vulkanGraphicsDriver.Present();
            }
            else
            {
                ((OpenGLGraphicsDriver)GraphicsDriver).Present();
            }
        }

        public void SwapBuffers()
        {
            eglContext?.SwapBuffers();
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
                if (eglContext?.HasSurface == true)
                {
                    eglContext.MakeCurrent();
                }

                GraphicsDriver.Dispose();
            }
            finally
            {
                graphicsApi?.Dispose();
                eglContext?.Dispose();
                if (vulkanLoaderHandle != 0)
                {
                    NativeLibrary.Free(vulkanLoaderHandle);
                    vulkanLoaderHandle = 0;
                }
            }
        }
    }
}
