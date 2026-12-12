using WindEngine.Graphics.Rendering;
using System;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.OpenHarmony
{
    internal unsafe sealed class OpenHarmonyEglContext : IDisposable
    {
        private const int EglNone = 0x3038;
        private const int EglSurfaceType = 0x3033;
        private const int EglWindowBit = 0x0004;
        private const int EglRedSize = 0x3024;
        private const int EglGreenSize = 0x3023;
        private const int EglBlueSize = 0x3022;
        private const int EglAlphaSize = 0x3021;
        private const int EglDepthSize = 0x3025;
        private const int EglRenderableType = 0x3040;
        private const int EglOpenGles2Bit = 0x0004;
        private const int EglOpenGles3Bit = 0x0040;
        private const int EglOpenGlBit = 0x0008;
        private const int EglContextMajorVersion = 0x3098;
        private const int EglContextMinorVersion = 0x30FB;
        private const int EglContextOpenGlProfileMask = 0x30FD;
        private const int EglContextOpenGlCoreProfileBit = 0x00000001;
        private const uint EglOpenGlesApi = 0x30A0;
        private const uint EglOpenGlApi = 0x30A2;
        private nint display;
        private nint config;
        private nint surface;
        private nint context;
        private bool disposed;
        private OpenHarmonyEglContext(GraphicsBackend backend, nint display, nint config, nint context)
        {
            Backend = backend;
            this.display = display;
            this.config = config;
            this.context = context;
        }

        public GraphicsBackend Backend { get; }
        public bool HasSurface => !disposed && surface != 0;

        public static OpenHarmonyEglContext Create(nint nativeWindow, GraphicsBackend backend)
        {
            EglInitialization initialization = InitializeBackend(backend);
            OpenHarmonyEglContext eglContext = new(backend, initialization.Display, initialization.Config, initialization.Context);
            try
            {
                eglContext.AttachWindowSurface(nativeWindow);
            }
            catch
            {
                eglContext.Dispose();
                throw;
            }

            Hilog.Info("WindEngine", $"EGL {initialization.MajorVersion}.{initialization.MinorVersion} initialized for {backend}.");
            return eglContext;
        }

        public static bool TryProbe(GraphicsBackend backend, out string unavailableReason)
        {
            try
            {
                EglInitialization initialization = InitializeBackend(backend);
                _ = eglDestroyContext(initialization.Display, initialization.Context);
                _ = eglTerminate(initialization.Display);
                unavailableReason = null;
                return true;
            }
            catch (Exception ex)
            {
                unavailableReason = ex.Message;
                return false;
            }
        }

        public static bool TryQueryOpenGLSupport(out string unavailableReason)
        {
            try
            {
                nint queryPointer = GetProcAddressCore("OH_Graphics_QueryGL");
                if (queryPointer == 0)
                {
                    unavailableReason = "OH_Graphics_QueryGL is unavailable; use OpenGL ES.";
                    return false;
                }

                delegate* unmanaged[Cdecl]<uint> queryOpenGL = (delegate* unmanaged[Cdecl]<uint>)queryPointer;
                if (queryOpenGL() == 0)
                {
                    unavailableReason = "OH_Graphics_QueryGL selected OpenGL ES for this device.";
                    return false;
                }

                unavailableReason = null;
                return true;
            }
            catch (Exception ex)
            {
                unavailableReason = $"OH_Graphics_QueryGL failed: {ex.Message}";
                return false;
            }
        }

        public void AttachWindowSurface(nint nativeWindow)
        {
            ThrowIfDisposed();
            if (nativeWindow == 0)
            {
                throw new ArgumentException("A valid OpenHarmony native window is required.", nameof(nativeWindow));
            }

            DestroySurface();
            int[] surfaceAttributes = [EglNone];
            fixed (int* surfaceAttributesPointer = surfaceAttributes)
            {
                surface = eglCreateWindowSurface(display, config, nativeWindow, surfaceAttributesPointer);
            }

            if (surface == 0)
            {
                throw CreateEglException("eglCreateWindowSurface");
            }

            MakeCurrent();
        }

        public void DestroySurface()
        {
            if (disposed || display == 0 || surface == 0)
            {
                return;
            }

            _ = eglMakeCurrent(display, 0, 0, 0);
            _ = eglDestroySurface(display, surface);
            surface = 0;
        }

        public void MakeCurrent()
        {
            ThrowIfDisposed();
            if (surface == 0)
            {
                throw new InvalidOperationException("The OpenHarmony EGL window surface is unavailable.");
            }

            if (eglMakeCurrent(display, surface, surface, context) == 0)
            {
                throw CreateEglException("eglMakeCurrent");
            }
        }

        public void SwapBuffers()
        {
            ThrowIfDisposed();
            if (surface == 0)
            {
                throw new InvalidOperationException("The OpenHarmony EGL window surface is unavailable.");
            }

            if (eglSwapBuffers(display, surface) == 0)
            {
                throw CreateEglException("eglSwapBuffers");
            }
        }

        public nint GetProcAddress(string name)
        {
            return GetProcAddressCore(name);
        }

        private static nint GetProcAddressCore(string name)
        {
            nint namePointer = Marshal.StringToHGlobalAnsi(name);
            try
            {
                return eglGetProcAddress(namePointer);
            }
            finally
            {
                Marshal.FreeHGlobal(namePointer);
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            if (display != 0)
            {
                DestroySurface();
                if (context != 0)
                {
                    _ = eglDestroyContext(display, context);
                    context = 0;
                }

                _ = eglTerminate(display);
                display = 0;
            }

            disposed = true;
        }

        private static EglInitialization InitializeBackend(GraphicsBackend backend)
        {
            if (backend != GraphicsBackend.OpenGLES && backend != GraphicsBackend.OpenGL)
            {
                throw new ArgumentOutOfRangeException(nameof(backend), backend, "Unsupported EGL graphics backend.");
            }

            nint display = 0;
            nint context = 0;
            try
            {
                display = eglGetDisplay(0);
                if (display == 0)
                {
                    throw CreateEglException("eglGetDisplay");
                }

                if (eglInitialize(display, out int major, out int minor) == 0)
                {
                    throw CreateEglException("eglInitialize");
                }

                uint clientApi = backend == GraphicsBackend.OpenGLES ? EglOpenGlesApi : EglOpenGlApi;
                if (eglBindAPI(clientApi) == 0)
                {
                    throw CreateEglException(backend == GraphicsBackend.OpenGLES ? "eglBindAPI(EGL_OPENGL_ES_API)" : "eglBindAPI(EGL_OPENGL_API)");
                }

                nint ChooseWindowConfig(int depthBits, int renderableType)
                {
                    int* attributes = stackalloc int[] { EglSurfaceType, EglWindowBit, EglRedSize, 8, EglGreenSize, 8, EglBlueSize, 8, EglAlphaSize, 8, EglDepthSize, depthBits, EglRenderableType, renderableType, EglNone };
                    nint selected = 0;
                    int count = 0;
                    if (eglChooseConfig(display, attributes, &selected, 1, &count) == 0)
                    {
                        if (renderableType == EglOpenGles3Bit) return 0;
                        throw CreateEglException($"eglChooseConfig({backend})");
                    }
                    return count > 0 ? selected : 0;
                }
                nint FindConfig(int type)
                {
                    nint config = ChooseWindowConfig(24, type);
                    return config != 0 ? config : ChooseWindowConfig(16, type);
                }

                nint CreateContext(nint config, ReadOnlySpan<int> attributes)
                {
                    fixed (int* pointer = attributes)
                        return eglCreateContext(display, config, 0, pointer);
                }

                nint config;
                if (backend == GraphicsBackend.OpenGLES)
                {
                    config = FindConfig(EglOpenGles3Bit);
                    if (config != 0)
                    {
                        context = CreateContext(config, [EglContextMajorVersion, 3, EglContextMinorVersion, 1, EglNone]);
                        if (context == 0) context = CreateContext(config, [EglContextMajorVersion, 3, EglNone]);
                    }
                    if (context == 0)
                    {
                        config = FindConfig(EglOpenGles2Bit);
                        if (config != 0) context = CreateContext(config, [EglContextMajorVersion, 2, EglNone]);
                    }
                }
                else
                {
                    config = FindConfig(EglOpenGlBit);
                    if (config != 0)
                    {
                        context = CreateContext(config, [EglContextMajorVersion, 4, EglContextMinorVersion, 3, EglContextOpenGlProfileMask, EglContextOpenGlCoreProfileBit, EglNone]);
                        if (context == 0)
                            context = CreateContext(config, [EglContextMajorVersion, 4, EglContextMinorVersion, 2, EglContextOpenGlProfileMask, EglContextOpenGlCoreProfileBit, EglNone]);
                        if (context == 0)
                            context = CreateContext(config, [EglContextMajorVersion, 3, EglContextMinorVersion, 2, EglContextOpenGlProfileMask, EglContextOpenGlCoreProfileBit, EglNone]);
                    }
                }
                if (config == 0) throw new NotSupportedException($"No EGL {backend} window configuration provides a depth buffer.");

                if (context == 0)
                {
                    throw CreateEglException($"eglCreateContext({backend})");
                }

                return new EglInitialization(display, config, context, major, minor);
            }
            catch
            {
                if (context != 0)
                {
                    _ = eglDestroyContext(display, context);
                }

                if (display != 0)
                {
                    _ = eglTerminate(display);
                }

                throw;
            }
        }

        private static InvalidOperationException CreateEglException(string operation)
        {
            return new InvalidOperationException($"OpenHarmony {operation} failed with EGL error 0x{eglGetError():X4}.");
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(OpenHarmonyEglContext));
            }
        }

        [DllImport("libEGL.so")]
        private static extern nint eglGetDisplay(nint displayId);
        [DllImport("libEGL.so")]
        private static extern int eglInitialize(nint display, out int major, out int minor);
        [DllImport("libEGL.so")]
        private static extern int eglBindAPI(uint api);
        [DllImport("libEGL.so")]
        private static extern int eglChooseConfig(nint display, int* attribList, nint* configs, int configSize, int* numConfig);
        [DllImport("libEGL.so")]
        private static extern nint eglCreateWindowSurface(nint display, nint config, nint nativeWindow, int* attribList);
        [DllImport("libEGL.so")]
        private static extern nint eglCreateContext(nint display, nint config, nint shareContext, int* attribList);
        [DllImport("libEGL.so")]
        private static extern int eglMakeCurrent(nint display, nint draw, nint read, nint context);
        [DllImport("libEGL.so")]
        private static extern int eglSwapBuffers(nint display, nint surface);
        [DllImport("libEGL.so")]
        private static extern int eglDestroySurface(nint display, nint surface);
        [DllImport("libEGL.so")]
        private static extern int eglDestroyContext(nint display, nint context);
        [DllImport("libEGL.so")]
        private static extern int eglTerminate(nint display);
        [DllImport("libEGL.so")]
        private static extern int eglGetError();
        [DllImport("libEGL.so", EntryPoint = "eglGetProcAddress")]
        private static extern nint eglGetProcAddress(nint procname);
        private readonly struct EglInitialization
        {
            public EglInitialization(nint display, nint config, nint context, int majorVersion, int minorVersion)
            {
                Display = display;
                Config = config;
                Context = context;
                MajorVersion = majorVersion;
                MinorVersion = minorVersion;
            }

            public nint Display { get; }
            public nint Config { get; }
            public nint Context { get; }
            public int MajorVersion { get; }
            public int MinorVersion { get; }
        }
    }
}
