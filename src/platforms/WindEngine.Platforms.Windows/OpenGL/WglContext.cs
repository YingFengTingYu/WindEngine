namespace WindEngine.Platforms.Windows
{
    using WindEngine.App;
    using WindEngine.Graphics.OpenGL.Bindings;
    using GL = WindEngine.Graphics.OpenGL.Bindings.OpenGLApi;
    using System;
    using System.ComponentModel;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Threading;
#if NET35
    using NativeLibrary = ILBackport.Desktop.SystemLibrary;
#endif

    internal sealed unsafe class WglContext : IDisposable
    {
        private readonly IntPtr windowHandle;
        private readonly int ownerThreadId;
        private readonly string driverDescription;
        private IntPtr deviceContext;
        private IntPtr renderingContext;
        private IntPtr openGLLibrary;
        private bool disposed;
        private WglContext(IntPtr windowHandle, IntPtr deviceContext, IntPtr renderingContext, IntPtr openGLLibrary, bool fixedFunction)
        {
            this.windowHandle = windowHandle;
            this.deviceContext = deviceContext;
            this.renderingContext = renderingContext;
            this.openGLLibrary = openGLLibrary;
            this.ownerThreadId = Thread.CurrentThread.ManagedThreadId;
            Gl = fixedFunction ? GL.GetFixedFunctionApi(GetProcAddress) : GL.GetApi(GetProcAddress);
            this.driverDescription = $"{Gl.GetStringS(StringName.Vendor)} / {Gl.GetStringS(StringName.Renderer)} / {Gl.GetStringS(StringName.Version)}";
        }

        public GL Gl { get; }

        private bool defaultSync;
        private PresentationSupport current;
        private PresentMode requested;

        public void SetVerticalSync(bool enabled)
        {
            defaultSync = enabled;
            current = SetInterval(PresentMode.PlatformDefault);
        }

        internal PresentationSupport Configure(PresentMode mode)
        {
            if (requested == mode && current.Control != PresentationControl.Rejected) return current;
            requested = mode;
            return current = SetInterval(mode);
        }

        private PresentationSupport SetInterval(PresentMode mode)
        {
            MakeCurrent();
            nint pointer = WglNative.GetProcAddress("wglSwapIntervalEXT");
            nint extensions = WglNative.GetProcAddress("wglGetExtensionsStringARB");
            string names = IsInvalidProcAddress(extensions) ? "" :
                " " + Marshal.PtrToStringAnsi(((delegate* unmanaged[Stdcall]<nint, nint>)extensions)(deviceContext)) + " ";
            if (IsInvalidProcAddress(pointer) || (names.Length != 0 && !names.Contains(" WGL_EXT_swap_control ")))
                return new(PresentMode.PlatformDefault, PresentModes.None, PresentationControl.Unknown,
                    Reason: "WGL swap control unavailable.");

            var modes = PresentModes.Synced | PresentModes.Immediate;
            bool adaptive = names.Contains(" WGL_EXT_swap_control_tear ");
            if (adaptive) modes |= PresentModes.Adaptive;
            int interval = mode == PresentMode.Immediate || (mode == PresentMode.PlatformDefault && !defaultSync)
                ? 0 : mode == PresentMode.Adaptive && adaptive ? -1 : 1;
            var set = (delegate* unmanaged[Stdcall]<int, int>)pointer;
            if (set(interval) == 0)
            {
                if (interval != -1 || set(1) == 0)
                    return new(PresentMode.PlatformDefault, modes, PresentationControl.Rejected,
                        Reason: "wglSwapIntervalEXT failed.");
                interval = 1;
                modes &= ~PresentModes.Adaptive;
            }
            nint read = WglNative.GetProcAddress("wglGetSwapIntervalEXT");
            bool known = !IsInvalidProcAddress(read);
            if (known) interval = ((delegate* unmanaged[Stdcall]<int>)read)();
            return PresentationSupport.Selected(interval == 0 ? PresentMode.Immediate :
                interval < 0 ? PresentMode.Adaptive : PresentMode.Synced, modes,
                known ? PresentationControl.Applied : PresentationControl.Requested);
        }

        public static WglContext Create(IntPtr windowHandle, bool fixedFunction = false)
        {
            if (windowHandle == IntPtr.Zero)
            {
                throw new ArgumentException("A valid window handle is required.", nameof(windowHandle));
            }

            IntPtr deviceContext = WglNative.GetDC(windowHandle);
            if (deviceContext == IntPtr.Zero)
            {
                throw CreateWin32Exception("GetDC");
            }

            IntPtr bootstrapContext = IntPtr.Zero;
            IntPtr renderingContext = IntPtr.Zero;
            IntPtr openGLLibrary = IntPtr.Zero;
            try
            {
                // A window can already have a pixel format. SetPixelFormat can only run once.
                if (WglNative.GetPixelFormat(deviceContext) == 0)
                {
                    WglNative.PixelFormatDescriptor descriptor = new()
                    {
                        Size = checked((ushort)sizeof(WglNative.PixelFormatDescriptor)),
                        Version = 1,
                        Flags = WglNative.DrawToWindow | WglNative.SupportOpenGL | WglNative.DoubleBuffer,
                        PixelType = WglNative.TypeRgba,
                        ColorBits = 32,
                        AlphaBits = 8,
                        DepthBits = 24,
                        StencilBits = 0,
                        LayerType = WglNative.MainPlane
                    };
                    int pixelFormat = WglNative.ChoosePixelFormat(deviceContext, ref descriptor);
                    if (pixelFormat == 0)
                    {
                        throw CreateWin32Exception("ChoosePixelFormat");
                    }

                    if (!WglNative.SetPixelFormat(deviceContext, pixelFormat, ref descriptor))
                    {
                        throw CreateWin32Exception("SetPixelFormat");
                    }
                }

                bootstrapContext = WglNative.CreateContext(deviceContext);
                if (bootstrapContext == IntPtr.Zero)
                {
                    throw CreateWin32Exception("wglCreateContext");
                }

                if (!WglNative.MakeCurrent(deviceContext, bootstrapContext))
                {
                    throw CreateWin32Exception("wglMakeCurrent");
                }

                IntPtr createContextAddress = WglNative.GetProcAddress("wglCreateContextAttribsARB");
                if (!fixedFunction && !IsInvalidProcAddress(createContextAddress))
                {
                    var createContext = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int*, IntPtr>)createContextAddress;
                    int[] contextAttributes = [WglNative.ContextMajorVersionArb, 4, WglNative.ContextMinorVersionArb, 3, WglNative.ContextProfileMaskArb, WglNative.ContextCoreProfileBitArb, 0];
                    fixed (int* attributes = contextAttributes)
                    {
                        renderingContext = createContext(deviceContext, IntPtr.Zero, attributes);
                        if (renderingContext == IntPtr.Zero)
                        {
                            attributes[3] = 2;
                            renderingContext = createContext(deviceContext, IntPtr.Zero, attributes);
                        }
                        if (renderingContext == IntPtr.Zero)
                        {
                            attributes[1] = 3;
                            renderingContext = createContext(deviceContext, IntPtr.Zero, attributes);
                        }
                    }
                }

                // The bootstrap context already provides the driver's compatibility profile.
                if (renderingContext == IntPtr.Zero)
                    renderingContext = bootstrapContext;
                else
                {
                    _ = WglNative.MakeCurrent(IntPtr.Zero, IntPtr.Zero);
                    _ = WglNative.DeleteContext(bootstrapContext);
                }
                bootstrapContext = IntPtr.Zero;
                if (!WglNative.MakeCurrent(deviceContext, renderingContext))
                {
                    throw CreateWin32Exception("wglMakeCurrent(OpenGL Core)");
                }

                if (!NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, "opengl32.dll"), out openGLLibrary))
                    throw new DllNotFoundException("System opengl32.dll is unavailable.");
                return new WglContext(windowHandle, deviceContext, renderingContext, openGLLibrary, fixedFunction);
            }
            catch
            {
                _ = WglNative.MakeCurrent(IntPtr.Zero, IntPtr.Zero);
                if (renderingContext != IntPtr.Zero)
                {
                    _ = WglNative.DeleteContext(renderingContext);
                }

                if (bootstrapContext != IntPtr.Zero)
                {
                    _ = WglNative.DeleteContext(bootstrapContext);
                }

                if (openGLLibrary != IntPtr.Zero)
                {
                    NativeLibrary.Free(openGLLibrary);
                }

                _ = WglNative.ReleaseDC(windowHandle, deviceContext);
                throw;
            }
        }

        public void MakeCurrent()
        {
            ThrowIfDisposed();
            if (Thread.CurrentThread.ManagedThreadId != this.ownerThreadId)
            {
                throw new InvalidOperationException($"OpenGL context belongs to thread {this.ownerThreadId}, not thread {Thread.CurrentThread.ManagedThreadId}.");
            }

            IntPtr previousContext = WglNative.GetCurrentContext();
            IntPtr previousDc = WglNative.GetCurrentDC();
            // 窗口缩放不要求重新绑定。重复绑定会再次校验 DC；失败还会解除原本有效的上下文。
            // 同时检查上下文和 DC，仍能恢复被其他原生组件切走的绑定。
            if (previousContext == this.renderingContext && previousDc == this.deviceContext)
            {
                return;
            }

            if (!WglNative.MakeCurrent(this.deviceContext, this.renderingContext))
            {
                // 后续诊断 API 可能改写 LastError，必须先保存原始错误。
                int error = Marshal.GetLastWin32Error();
                throw CreateBindingException(error, previousContext, previousDc);
            }
        }

        private Win32Exception CreateBindingException(int error, IntPtr previousContext, IntPtr previousDc)
        {
#if NET35
            return new Win32Exception(error, $"OpenGL wglMakeCurrent failed on thread {ownerThreadId}. Driver: {driverDescription}");
#else
            bool hasTransform = WglNative.GetWorldTransform(this.deviceContext, out WglNative.Transform transform);
            _ = WglNative.GetViewportOrgEx(this.deviceContext, out Win32Native.POINT viewportOrigin);
            _ = WglNative.GetWindowOrgEx(this.deviceContext, out Win32Native.POINT windowOrigin);
            _ = WglNative.GetViewportExtEx(this.deviceContext, out Win32Native.POINT viewportExtent);
            _ = WglNative.GetWindowExtEx(this.deviceContext, out Win32Native.POINT windowExtent);
            string transformText = hasTransform ? FormattableString.Invariant($"[{transform.M11},{transform.M12},{transform.M21},{transform.M22},{transform.Dx},{transform.Dy}]") : "unavailable";
            return new Win32Exception(error, $"OpenGL wglMakeCurrent failed: {new Win32Exception(error).Message}\n" + $"Thread={Thread.CurrentThread.ManagedThreadId}, owner={this.ownerThreadId}; " + $"HWND=0x{this.windowHandle:X}, valid={WglNative.IsWindow(this.windowHandle)}; " + $"HDC=0x{this.deviceContext:X}, DC window=0x{WglNative.WindowFromDC(this.deviceContext):X}; " + $"HGLRC=0x{this.renderingContext:X}, previous=0x{previousContext:X}/0x{previousDc:X}.\n" + $"PixelFormat={Win32Native.GetPixelFormat(this.deviceContext)}, " + $"MapMode={WglNative.GetMapMode(this.deviceContext)}, GraphicsMode={WglNative.GetGraphicsMode(this.deviceContext)}, " + $"ViewportOrigin=({viewportOrigin.x},{viewportOrigin.y}), " + $"WindowOrigin=({windowOrigin.x},{windowOrigin.y}), " + $"ViewportExtent=({viewportExtent.x},{viewportExtent.y}), " + $"WindowExtent=({windowExtent.x},{windowExtent.y}), Transform={transformText}.\n" + $"Driver: {this.driverDescription}");
#endif
        }

        public void SwapBuffers()
        {
            ThrowIfDisposed();
            if (!WglNative.SwapBuffers(this.deviceContext))
            {
                throw CreateWin32Exception("SwapBuffers");
            }
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            Gl.Dispose();
            _ = WglNative.MakeCurrent(IntPtr.Zero, IntPtr.Zero);
            if (this.renderingContext != IntPtr.Zero)
            {
                _ = WglNative.DeleteContext(this.renderingContext);
                this.renderingContext = IntPtr.Zero;
            }

            if (this.deviceContext != IntPtr.Zero)
            {
                _ = WglNative.ReleaseDC(this.windowHandle, this.deviceContext);
                this.deviceContext = IntPtr.Zero;
            }

            if (this.openGLLibrary != IntPtr.Zero)
            {
                NativeLibrary.Free(this.openGLLibrary);
                this.openGLLibrary = IntPtr.Zero;
            }
        }

        private IntPtr GetProcAddress(string name)
        {
            IntPtr address = WglNative.GetProcAddress(name);
            if (IsInvalidProcAddress(address))
            {
                if (!NativeLibrary.TryGetExport(this.openGLLibrary, name, out address))
                {
                    return IntPtr.Zero;
                }
            }

            return address;
        }

        private static bool IsInvalidProcAddress(IntPtr address)
        {
            return address == IntPtr.Zero || address == new IntPtr(1) || address == new IntPtr(2) || address == new IntPtr(3) || address == new IntPtr(-1);
        }

        private static Win32Exception CreateWin32Exception(string operation)
        {
            return new Win32Exception(Marshal.GetLastWin32Error(), $"OpenGL {operation} failed.");
        }

        private void ThrowIfDisposed()
        {
            if (this.disposed)
            {
                throw new ObjectDisposedException(nameof(WglContext));
            }
        }
    }

    internal static class WglSupport
    {
        public static bool TryProbe(out string unavailableReason)
        {
            if (!File.Exists(Path.Combine(Environment.SystemDirectory, "opengl32.dll")))
            {
                unavailableReason = "opengl32.dll is not available";
                return false;
            }

            unavailableReason = null;
            return true;
        }
    }

    internal static class WglNative
    {
        public const uint DoubleBuffer = 0x00000001;
        public const uint DrawToWindow = 0x00000004;
        public const uint SupportOpenGL = 0x00000020;
        public const byte TypeRgba = 0;
        public const byte MainPlane = 0;
        public const int ContextMajorVersionArb = 0x2091;
        public const int ContextMinorVersionArb = 0x2092;
        public const int ContextProfileMaskArb = 0x9126;
        public const int ContextCoreProfileBitArb = 0x00000001;
#if !NET35
        [StructLayout(LayoutKind.Sequential)]
        public struct Transform
        {
            public float M11;
            public float M12;
            public float M21;
            public float M22;
            public float Dx;
            public float Dy;
        }

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr windowHandle);
        [DllImport("user32.dll")]
        public static extern IntPtr WindowFromDC(IntPtr deviceContext);
        [DllImport("gdi32.dll")]
        public static extern int GetMapMode(IntPtr deviceContext);
        [DllImport("gdi32.dll")]
        public static extern int GetGraphicsMode(IntPtr deviceContext);
        [DllImport("gdi32.dll")]
        public static extern bool GetWorldTransform(IntPtr deviceContext, out Transform transform);
        [DllImport("gdi32.dll")]
        public static extern bool GetViewportOrgEx(IntPtr deviceContext, out Win32Native.POINT origin);
        [DllImport("gdi32.dll")]
        public static extern bool GetWindowOrgEx(IntPtr deviceContext, out Win32Native.POINT origin);
        [DllImport("gdi32.dll")]
        public static extern bool GetViewportExtEx(IntPtr deviceContext, out Win32Native.POINT extent);
        [DllImport("gdi32.dll")]
        public static extern bool GetWindowExtEx(IntPtr deviceContext, out Win32Native.POINT extent);
#endif
        [DllImport("opengl32.dll", EntryPoint = "wglGetCurrentContext", ExactSpelling = true)]
        public static extern IntPtr GetCurrentContext();
        [DllImport("opengl32.dll", EntryPoint = "wglGetCurrentDC", ExactSpelling = true)]
        public static extern IntPtr GetCurrentDC();
        [StructLayout(LayoutKind.Sequential)]
        public struct PixelFormatDescriptor
        {
            public ushort Size;
            public ushort Version;
            public uint Flags;
            public byte PixelType;
            public byte ColorBits;
            public byte RedBits;
            public byte RedShift;
            public byte GreenBits;
            public byte GreenShift;
            public byte BlueBits;
            public byte BlueShift;
            public byte AlphaBits;
            public byte AlphaShift;
            public byte AccumBits;
            public byte AccumRedBits;
            public byte AccumGreenBits;
            public byte AccumBlueBits;
            public byte AccumAlphaBits;
            public byte DepthBits;
            public byte StencilBits;
            public byte AuxBuffers;
            public byte LayerType;
            public byte Reserved;
            public uint LayerMask;
            public uint VisibleMask;
            public uint DamageMask;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr GetDC(IntPtr windowHandle);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern int ReleaseDC(IntPtr windowHandle, IntPtr deviceContext);
        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern int GetPixelFormat(IntPtr deviceContext);
        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern int ChoosePixelFormat(IntPtr deviceContext, ref PixelFormatDescriptor descriptor);
        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern bool SetPixelFormat(IntPtr deviceContext, int format, ref PixelFormatDescriptor descriptor);
        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern bool SwapBuffers(IntPtr deviceContext);
        [DllImport("opengl32.dll", EntryPoint = "wglCreateContext", ExactSpelling = true, SetLastError = true)]
        public static extern IntPtr CreateContext(IntPtr deviceContext);
        [DllImport("opengl32.dll", EntryPoint = "wglDeleteContext", ExactSpelling = true, SetLastError = true)]
        public static extern bool DeleteContext(IntPtr renderingContext);
        [DllImport("opengl32.dll", EntryPoint = "wglMakeCurrent", ExactSpelling = true, SetLastError = true)]
        public static extern bool MakeCurrent(IntPtr deviceContext, IntPtr renderingContext);
        [DllImport("opengl32.dll", EntryPoint = "wglGetProcAddress", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        public static extern IntPtr GetProcAddress([MarshalAs(UnmanagedType.LPStr)] string name);
    }
}
