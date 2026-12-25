using WindEngine.Graphics.OpenGL;
using WindEngine.Platforms.Android;
using WindEngine.Graphics.OpenGL.Bindings;
using GL = WindEngine.Graphics.OpenGL.Bindings.OpenGLApi;
using System;

namespace WindEngine.Platforms.Android
{
    internal unsafe sealed class AndroidNativeEglContext : IDisposable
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
        private const int EglOpenGles1Bit = 0x0001;
        private const int EglOpenGles2Bit = 0x0004;
        private const int EglOpenGles3Bit = 0x0040;
        private const int EglContextClientVersion = 0x3098;
        private const int EglContextMinorVersion = 0x30FB;
        private const int EglNativeVisualId = 0x302E;
        private const int EglSuccess = 0x3000;
        internal const int EglBadAlloc = 0x3003;
        internal const int EglBadNativeWindow = 0x300B;
        internal const int EglBadSurface = 0x300D;
        internal const int EglContextLost = 0x300E;
        private nint display;
        private nint config;
        private nint surface;
        private nint context;
        private nint glesLibrary;
        private bool disposed;
        private AndroidNativeEglContext(nint display)
        {
            this.display = display;
        }

        public GL Gl { get; private set; }

        public static AndroidNativeEglContext Create(nint nativeWindow)
        {
            nint display = EglNative.GetDisplay(0);
            if (display == 0)
            {
                throw CreateException("eglGetDisplay");
            }

            if (EglNative.Initialize(display, out int major, out int minor) == 0)
            {
                throw CreateException("eglInitialize");
            }

            nint ChooseWindowConfig(int depthBits, int renderableType)
            {
                bool legacy = renderableType == EglOpenGles1Bit;
                int* attributes = stackalloc int[] { EglSurfaceType, EglWindowBit, EglRedSize, legacy ? 5 : 8,
                    EglGreenSize, legacy ? 6 : 8, EglBlueSize, legacy ? 5 : 8, EglAlphaSize, legacy ? 0 : 8,
                    EglDepthSize, depthBits, EglRenderableType, renderableType, EglNone };
                nint selected = 0;
                int count = 0;
                if (EglNative.ChooseConfig(display, attributes, &selected, 1, &count) == 0)
                {
                    if (renderableType == EglOpenGles3Bit) return 0;
                    throw CreateException("eglChooseConfig");
                }
                return count > 0 ? selected : 0;
            }
            nint CreateContext(nint selectedConfig, ReadOnlySpan<int> attributes)
            {
                fixed (int* pointer = attributes)
                    return EglNative.CreateContext(display, selectedConfig, 0, pointer);
            }

            AndroidNativeEglContext eglContext = new(display);
            try
            {
                nint config = ChooseWindowConfig(24, EglOpenGles3Bit);
                if (config == 0) config = ChooseWindowConfig(16, EglOpenGles3Bit);
                nint context = config == 0 ? 0 : CreateContext(config, [EglContextClientVersion, 3, EglContextMinorVersion, 1, EglNone]);
                if (context == 0 && config != 0)
                    context = CreateContext(config, [EglContextClientVersion, 3, EglNone]);
                if (context == 0)
                {
                    config = ChooseWindowConfig(24, EglOpenGles2Bit);
                    if (config == 0) config = ChooseWindowConfig(16, EglOpenGles2Bit);
                    if (config != 0) context = CreateContext(config, [EglContextClientVersion, 2, EglNone]);
                }
                bool legacy = context == 0;
                if (legacy)
                {
                    config = ChooseWindowConfig(0, EglOpenGles1Bit);
                    if (config != 0) context = CreateContext(config, [EglContextClientVersion, 1, EglNone]);
                }

                if (context == 0)
                {
                    throw CreateException("eglCreateContext");
                }

                eglContext.config = config;
                eglContext.context = context;
                eglContext.AttachWindowSurface(nativeWindow);
                // Older EGL implementations may expose only extension functions via eglGetProcAddress.
                System.Runtime.InteropServices.NativeLibrary.TryLoad(legacy ? "libGLESv1_CM.so" : "libGLESv2.so", out eglContext.glesLibrary);
                eglContext.Gl = GL.GetApi(eglContext.GetGlEntry);
                AndroidLog.Info("WindEngine", $"EGL initialized {major}.{minor}.");
                return eglContext;
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, eglContext.Dispose);
            }
        }

        private nint GetGlEntry(string name) => glesLibrary != 0 &&
            System.Runtime.InteropServices.NativeLibrary.TryGetExport(glesLibrary, name, out nint address)
            ? address : EglNative.GetProcAddress(name);

        public bool HasSurface => !disposed && surface != 0;

        public void AttachWindowSurface(nint nativeWindow)
        {
            ThrowIfDisposed();
            DestroySurface();
            int nativeVisualId = GetConfigAttribute(EglNativeVisualId);
            int geometryResult = AndroidWindow.ANativeWindow_setBuffersGeometry((ANativeWindow*)nativeWindow, 0, 0, nativeVisualId);
            if (geometryResult < 0)
            {
                throw new GraphicsDeviceException($"ANativeWindow_setBuffersGeometry failed with status {geometryResult} for visual {nativeVisualId}.");
            }

            int[] surfaceAttributes = [EglNone];
            surface = CreateWindowSurface(display, config, nativeWindow, surfaceAttributes);
            if (surface == 0)
            {
                throw CreateException("eglCreateWindowSurface");
            }

            MakeCurrent();
        }

        public void DestroySurface()
        {
            if (disposed || display == 0 || surface == 0)
            {
                return;
            }

            if (EglNative.MakeCurrent(display, 0, 0, 0) == 0)
            {
                LogCleanupFailure("eglMakeCurrent(EGL_NO_SURFACE)");
            }

            if (EglNative.DestroySurface(display, surface) == 0)
            {
                LogCleanupFailure("eglDestroySurface");
            }

            surface = 0;
        }

        public void MakeCurrent()
        {
            ThrowIfDisposed();
            if (display == 0 || surface == 0 || context == 0)
            {
                throw new InvalidOperationException("EGL context does not have a window surface.");
            }

            if (EglNative.MakeCurrent(display, surface, surface, context) == 0)
            {
                throw CreateException("eglMakeCurrent");
            }
        }

        public void SwapBuffers()
        {
            ThrowIfDisposed();
            if (display == 0 || surface == 0)
            {
                throw new InvalidOperationException("EGL context does not have a window surface.");
            }

            if (EglNative.SwapBuffers(display, surface) == 0)
            {
                throw CreateException("eglSwapBuffers");
            }
        }

        public void PresentBootstrapFrame()
        {
            MakeCurrent();
            Gl.ClearColor(0.0f, 0.0f, 0.0f, 1.0f);
            Gl.Clear(ClearBufferMask.ColorBufferBit);
            SwapBuffers();
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            Gl?.Dispose();
            if (display != 0)
            {
                DestroySurface();
                if (context != 0)
                {
                    if (EglNative.DestroyContext(display, context) == 0)
                    {
                        LogCleanupFailure("eglDestroyContext");
                    }

                    context = 0;
                }

                if (EglNative.Terminate(display) == 0)
                {
                    LogCleanupFailure("eglTerminate");
                }

                display = 0;
            }

            if (glesLibrary != 0) System.Runtime.InteropServices.NativeLibrary.Free(glesLibrary);
            disposed = true;
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(AndroidNativeEglContext));
            }
        }

        private static nint CreateWindowSurface(nint display, nint config, nint nativeWindow, int[] attributes)
        {
            fixed (int* attributesPtr = attributes)
            {
                return EglNative.CreateWindowSurface(display, config, nativeWindow, attributesPtr);
            }
        }

        private int GetConfigAttribute(int attribute)
        {
            int value = 0;
            if (EglNative.GetConfigAttrib(display, config, attribute, &value) == 0)
            {
                throw CreateException($"eglGetConfigAttrib(0x{attribute:X4})");
            }

            return value;
        }

        private static AndroidEglException CreateException(string operation)
        {
            int errorCode = EglNative.GetError();
            return new AndroidEglException(operation, errorCode);
        }

        private static void LogCleanupFailure(string operation)
        {
            int errorCode = EglNative.GetError();
            if (errorCode != EglSuccess)
            {
                AndroidLog.Error("WindEngine", $"{operation} failed with EGL error 0x{errorCode:X4}.");
            }
        }
    }

    internal sealed class AndroidEglException : GraphicsDeviceException
    {
        public AndroidEglException(string operation, int errorCode) : base($"{operation} failed with EGL error 0x{errorCode:X4}.")
        {
            ErrorCode = errorCode;
        }

        public int ErrorCode { get; }
        public bool IsContextLost => ErrorCode == AndroidNativeEglContext.EglContextLost;
        public bool IsSurfaceInvalid => ErrorCode == AndroidNativeEglContext.EglBadNativeWindow || ErrorCode == AndroidNativeEglContext.EglBadSurface;
        public bool RequiresContextRebuild => IsContextLost || ErrorCode == AndroidNativeEglContext.EglBadAlloc;
    }
}
