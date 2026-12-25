using WindEngine.Assets.Storage;
using WindEngine.Platforms.Windows.Input.Sdl;
using WindEngine.Platforms.Windows.Input;
using WindEngine.Input;
using WindEngine.Platforms.Windows.Notifications;
using WindEngine.Platforms.Windows.Platform;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Decoding;
using WindEngine.Platforms.Windows.Audio;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Windows
{
    using WindEngine;
    using WindEngine.Platforms.Accessibility;
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Reflection;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Threading;

    public sealed class WindowsHost : IGraphicsDriverHost, IDisposable
    {
        private int InitialWidth => Options.Width;
        private int InitialHeight => Options.Height;
        public static string GetGameDataRoot(string gameName)
        {
            LooseAssetStorage.ValidateName(gameName);
            string local = Win32Native.GetLocalApplicationDataPath();
            if (string.IsNullOrEmpty(local)) throw new DirectoryNotFoundException("Windows local application data is unavailable.");
            return Path.Combine(local, gameName);
        }

        public GameStorage Storage { get; }
        public WindowOptions Options { get; }
        public WindowsWindowAppearance WindowAppearance { get; private set; }
        public FramePacingOptions FramePacing { get; }
        public bool VerticalSync => FramePacing.VerticalSync;
        public IRegistry Registry { get; }

        private readonly string windowClassName = "WindEngine_" + Guid.NewGuid().ToString("N");
        private const int WindowClippingStyle = Win32Native.WS_CLIPCHILDREN | Win32Native.WS_CLIPSIBLINGS;
        private const int TimerResolutionMilliseconds = 1;
        private const int SizingFrameTimerId = 1;
        private const uint WmGraphicsWork = Win32Native.WM_APP + 1;
        private readonly Win32Native.WndProc windowProcedure;
        private readonly Win32InputSource inputSource;
        private readonly bool useTouchPointerMessages = OperatingSystem.IsWindowsVersionAtLeast(6, 2);
        private readonly DesktopFrameLoop frames = new(TimeProvider.System);
        private readonly AppLoop loop = new();
        private readonly AutoResetEvent loopWake = new(false);
        private IWindowsGraphicsBackend graphicsBackend;
        private Application runtime;
        private WindowsUiAutomation accessibility;
        private bool returnedAutomationProvider;
        private Win32AudioEngine audio;
        private readonly MusicDecoderRegistry musicDecoders;
        private bool disposed;
        private bool started;
        private bool exitRequested;
        private bool clientBoundsChanged;
        private bool pendingClientSizeReset;
        private bool mouseCaptured;
        private bool mouseTracking;
        private bool fullScreen;
        private bool pendingFullscreenLayoutRefresh;
        private string fullscreenDisplayName;
        private Win32FullscreenLayout? compositedFullscreenLayout;
        private bool changingWindowBounds;
        private bool resizingOrMoving;
        private bool windowMinimized;
        private readonly Win32DynamicRefresh dynamicRefresh;
        private bool touchWindowRegistered;
        private bool sizingFrameTimerActive;
        private IntPtr pacingMonitor;
        private bool windowShown;
        private bool windowClassRegistered;
        private int windowedStyle;
        private Win32Native.RECT windowedRect;
        private Win32Native.WINDOWPLACEMENT? maximizedPlacement;
        private IntPtr largeIcon;
        private IntPtr smallIcon;
        private readonly Dictionary<(ReadOnlyMemory<byte> PngBytes, int Width, int Height, int HotSpotX, int HotSpotY), IntPtr> cursorCache = [];
        private IntPtr customCursor;
        public WindowsHost(WindowOptions options, WindowsGraphicsDrivers? drivers = null, IRegistry? registry = null, MusicDecoderRegistry? musicDecoders = null)
        {
            Options = options ?? throw new ArgumentNullException(nameof(options));
            WindowAppearance = options.Appearance ?? new();
            FramePacing = options.FramePacing ?? new FramePacingOptions();
            FramePacing.Validate();
            if (options.Width <= 0 || options.Height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options));
            }

            ClientWidth = options.Width;
            ClientHeight = options.Height;
            if (string.IsNullOrWhiteSpace(options.StorageDirectory))
            {
                throw new ArgumentException("A game-specific storage directory is required.");
            }

            Storage = GameStorage.InDirectory(options.StorageDirectory);
            var user = (DirectoryUserData)Storage.UserData;
            string userDirectory = user.DirectoryPath;
            Directory.CreateDirectory(userDirectory);
            const string bindings = "gamepad-bindings.json";
            DirectoryUserData.ImportFile(Path.Combine(options.StorageDirectory, bindings), Path.Combine(userDirectory, bindings));
            Registry = registry ?? new UserDataRegistry(Storage.UserData);
            this.musicDecoders = musicDecoders;
            this.inputSource = new Win32InputSource(Path.Combine(userDirectory, bindings));
            this.windowProcedure = WndProc;
            this.loop.SetWakeCallback(WakeLoop);
            TextInputHandler = new Win32TextInputHandler(this, this.loop);
            Win32Native.EnableDpiAwareness();
            try
            {
                CreateWindow();
                TextInputHandler.InitializeWindowContext();
                // DXGI requires process initialization before the first swap chain.
                dynamicRefresh = new(WindowHandle, Options.AllowDynamicRefreshRate, Win32Compositor.Shared);
                this.graphicsBackend = (drivers ?? WindowsGraphicsDrivers.CreateDefault()).Create(this);
                if (Options.StartFullScreen)
                    SetFullScreen(true, Options.StartupDisplayName);
                SetWindowTitle();
                this.inputSource.InitializeGamepad(WindowHandle);
                if (Options.EnableGravity) this.inputSource.EnableGravity(WindowHandle);
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        internal Win32TextInputHandler TextInputHandler { get; }
        public IntPtr WindowHandle { get; private set; }
        public int BackBufferWidth => ClientWidth;
        public int BackBufferHeight => ClientHeight;
        internal int ScreenFramebufferExtraWidth => this.compositedFullscreenLayout?.ExtraWidth ?? 0;
        internal int ScreenFramebufferExtraHeight => this.compositedFullscreenLayout?.ExtraHeight ?? 0;
        public bool IsActive { get; private set; } = true;
        public bool IsGraphicsThread => this.loop.CheckAccess();
        public bool IsRenderThread => IsGraphicsThread;
        public int ClientWidth { get; private set; }
        public int ClientHeight { get; private set; }
        public bool CanToggleFullScreen => true;
        public bool IsFullScreen => this.fullScreen;
        public int DisplayWidth => this.compositedFullscreenLayout?.Bounds.Width ?? Win32FullscreenLayout.CurrentBounds(WindowHandle).Width;
        public int DisplayHeight => this.compositedFullscreenLayout?.Bounds.Height ?? Win32FullscreenLayout.CurrentBounds(WindowHandle).Height;
        public static IReadOnlyList<WindowsDisplay> GetDisplays()
        {
            Win32Native.EnableDpiAwareness();
            return Win32FullscreenLayout.Enumerate().ConvertAll(monitor => monitor.ToDisplay());
        }
        public string GraphicsBackendName => this.graphicsBackend?.Name ?? "Unknown";

        public void Run(Func<AppHostServices, Application> createApp)
        {
            loop.VerifyAccess();
            ObjectDisposedException.ThrowIf(disposed, this);
            if (started) throw new InvalidOperationException("Host already used.");
            started = true;

            try
            {
                if (Options.EnableAudio)
                {
                    this.audio = new Win32AudioEngine(lowLatency: Registry.GetBool("audio.lowLatency") ?? false);
                }

                this.runtime = AppHostServices.Create(createApp, new(this.graphicsBackend.GraphicsDriver, this.inputSource, Registry, SetCursor)
                {
                    TextInput = TextInputHandler,
                    Audio = this.audio,
                    MusicDecoders = this.musicDecoders,
                    Loop = this.loop,
                    Presentation = PresentationHost.Desktop(FramePacing,
                        graphicsBackend is OpenGLWindowsGraphicsBackend gl ? gl.Configure : null,
                        dynamicRefresh: dynamicRefresh),
                    OpenMicrophoneAsync = static () => Task.FromResult<IMicrophoneCapture>(new Win32Microphone()),
                    SystemLanguageProvider = Win32Native.GetSystemLanguage,
                    Speech = new(static () => WindowsAccessibilityOutput.IsSupported, static preferred => Task.Run(() => WindowsAccessibilityOutput.GetInstalledVoices(preferred)), static () => new WindowsAccessibilityOutput()),
                    Storage = Storage,
                    Notifications = Win32Notifications.Create(Options.Title, Options.StorageDirectory, Options.NotificationLaunchArguments, () => WindowHandle),
                    Interaction = new(
                        () => Win32FileDialogs.PickAsync(WindowHandle),
                        (name, source) => Win32FileDialogs.SaveAsync(WindowHandle, name, source),
                        Win32FileDialogs.OpenUrlAsync,
                        (title, error) =>
                        {
                            ShowMessageBox(title, error.ToString());
                            return Task.CompletedTask;
                        })
                });
                this.runtime.Resize(ClientWidth, ClientHeight, Options.Width, Options.Height);
                this.runtime.Initialize();
                this.accessibility = new(WindowHandle, this.runtime);
                ShowInitializedWindow();
                SetWindowTitle();
                Win32Native.TimeBeginPeriod(TimerResolutionMilliseconds);
                try
                {
                    frames.Run(runtime, FramePacing, loopWake, () => exitRequested,
                        () => IsActive && !windowMinimized, PumpMessages, UpdateAndDraw);
                }
                finally
                {
                    runtime.Presentation.ResetTiming(suspended: true);
                    Win32Native.TimeEndPeriod(TimerResolutionMilliseconds);
                }
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        public void RequestExit()
        {
            this.exitRequested = true;
        }

        public void SetPreferredWindowSize(int width, int height)
        {
            if (WindowHandle == IntPtr.Zero || width <= 0 || height <= 0 || this.fullScreen)
            {
                return;
            }

            Win32Native.GetWindowDpi(WindowHandle, out uint dpiX, out _);
            Win32Native.RECT frame = default;
            Win32Native.AdjustWindowRectForDpi(ref frame, Win32Native.WS_OVERLAPPEDWINDOW, false, 0, dpiX);
            Win32Native.RECT bounds = new()
            {
                right = (int)Math.Min((long)width + frame.Width, int.MaxValue),
                bottom = (int)Math.Min((long)height + frame.Height, int.MaxValue)
            };
            int flags = Win32Native.SWP_NOMOVE | Win32Native.SWP_NOACTIVATE;
            IntPtr monitor = Win32Native.MonitorFromWindow(WindowHandle, Win32Native.MONITOR_DEFAULTTONEAREST);
            Win32Native.MONITORINFOEX monitorInfo = new()
            {
                cbSize = Marshal.SizeOf<Win32Native.MONITORINFOEX>()
            };
            if (monitor != IntPtr.Zero && Win32Native.GetMonitorInfo(monitor, ref monitorInfo) && Win32Native.GetWindowRect(WindowHandle, out Win32Native.RECT currentBounds))
            {
                bounds = FitWindowToWorkArea(currentBounds, bounds.Width, bounds.Height, monitorInfo.rcWork);
                flags &= ~Win32Native.SWP_NOMOVE;
            }

            this.changingWindowBounds = true;
            try
            {
                Win32Native.SetWindowPos(WindowHandle, Win32Native.HWND_TOP, bounds.left, bounds.top, bounds.Width, bounds.Height, flags);
            }
            finally
            {
                this.changingWindowBounds = false;
            }

            ApplyClientSizeChange();
            // 调整后的尺寸可能与当前窗口相同，运行时仍需要用实际尺寸更新缩放。
            this.clientBoundsChanged |= ClientWidth != width || ClientHeight != height;
        }

        internal static Win32Native.RECT FitWindowToWorkArea(Win32Native.RECT currentBounds, int width, int height, Win32Native.RECT workArea)
        {
            width = Math.Min(width, workArea.Width);
            height = Math.Min(height, workArea.Height);
            int left = Math.Clamp(currentBounds.left, workArea.left, workArea.right - width);
            int top = Math.Clamp(currentBounds.top, workArea.top, workArea.bottom - height);
            return new Win32Native.RECT
            {
                left = left,
                top = top,
                right = left + width,
                bottom = top + height
            };
        }

        public void SetFullScreen(bool isFullScreen)
        {
            if (isFullScreen != this.fullScreen)
                SetFullScreen(isFullScreen, null);
        }

        public void SetFullScreen(bool isFullScreen, string displayName)
        {
            if (WindowHandle == IntPtr.Zero || (this.fullScreen == isFullScreen &&
                (!isFullScreen || string.Equals(displayName, this.fullscreenDisplayName, StringComparison.OrdinalIgnoreCase))))
            {
                return;
            }

            this.changingWindowBounds = true;
            try
            {
                if (isFullScreen)
                {
                    var layout = Win32FullscreenLayout.Capture(WindowHandle, displayName, this.graphicsBackend.RequiresCompositedFullscreen);
                    if (!this.fullScreen)
                    {
                        this.windowedStyle = Win32Native.GetWindowLong(WindowHandle, Win32Native.GWL_STYLE) & ~Win32Native.WS_VISIBLE;
                        Win32Native.GetWindowRect(WindowHandle, out this.windowedRect);
                        Win32Native.WINDOWPLACEMENT placement = new() { length = (uint)Marshal.SizeOf<Win32Native.WINDOWPLACEMENT>() };
                        if (Win32Native.IsZoomed(WindowHandle) && Win32Native.GetWindowPlacement(WindowHandle, ref placement))
                            this.maximizedPlacement = placement;
                        Win32Native.SetWindowLong(WindowHandle, Win32Native.GWL_STYLE, GetWindowStyleForCurrentVisibility(Win32Native.WS_POPUP));
                    }
                    ApplyFullscreenLayout(layout);
                }
                else
                {
                    if (this.compositedFullscreenLayout.HasValue)
                    {
                        Win32FullscreenLayout.ClearRegion(WindowHandle);
                        this.compositedFullscreenLayout = null;
                        this.pendingClientSizeReset = true;
                    }

                    int restoredStyle = this.windowedStyle == 0 ? Win32Native.WS_OVERLAPPEDWINDOW : this.windowedStyle;
                    Win32Native.SetWindowLong(WindowHandle, Win32Native.GWL_STYLE, GetWindowStyleForCurrentVisibility(restoredStyle));
                    int restoreFlags = Win32Native.SWP_FRAMECHANGED | Win32Native.SWP_NOCOPYBITS;
                    if (this.maximizedPlacement is { } placement && Win32Native.SetWindowPlacement(WindowHandle, in placement))
                    {
                        Win32Native.SetWindowPos(WindowHandle, IntPtr.Zero, 0, 0, 0, 0, restoreFlags |
                            Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOZORDER | Win32Native.SWP_NOACTIVATE);
                    }
                    else
                    {
                        if (Win32Native.MonitorFromRect(in this.windowedRect, 0) == IntPtr.Zero)
                        {
                            IntPtr nearest = Win32Native.MonitorFromRect(in this.windowedRect, Win32Native.MONITOR_DEFAULTTONEAREST);
                            Win32Native.MONITORINFOEX info = new() { cbSize = Marshal.SizeOf<Win32Native.MONITORINFOEX>() };
                            if (Win32Native.GetMonitorInfo(nearest, ref info))
                                this.windowedRect = FitWindowToWorkArea(this.windowedRect, this.windowedRect.Width, this.windowedRect.Height, info.rcWork);
                        }
                        Win32Native.SetWindowPos(WindowHandle, Win32Native.HWND_TOP, this.windowedRect.left, this.windowedRect.top,
                            Math.Max(1, this.windowedRect.Width), Math.Max(1, this.windowedRect.Height), restoreFlags);
                    }
                    this.maximizedPlacement = null;
                    ApplyWindowIcons();
                    UpdateWindowAppearance();
                    this.fullscreenDisplayName = null;
                }
            }
            finally
            {
                this.changingWindowBounds = false;
            }

            this.fullScreen = isFullScreen;
            this.pendingFullscreenLayoutRefresh = false;
            ApplyClientSizeChange();
        }

        private void ApplyFullscreenLayout(Win32FullscreenLayout layout)
        {
            Win32Native.SetWindowPos(WindowHandle, Win32Native.HWND_TOP, layout.Bounds.left, layout.Bounds.top, layout.Bounds.Width + layout.ExtraWidth, layout.Bounds.Height + layout.ExtraHeight, Win32Native.SWP_FRAMECHANGED | Win32Native.SWP_NOCOPYBITS | Win32Native.SWP_NOACTIVATE);
            this.fullscreenDisplayName = layout.DisplayName;
            if (!this.graphicsBackend.RequiresCompositedFullscreen)
                return;
            layout.ApplyRegion(WindowHandle);
            this.compositedFullscreenLayout = layout;
            // 可见尺寸不变时，扩展方向仍可能改变，需要刷新交换链和屏幕视口。
            this.pendingClientSizeReset = true;
        }

        private void RefreshFullscreenLayout()
        {
            if (!this.pendingFullscreenLayoutRefresh)
            {
                return;
            }

            this.pendingFullscreenLayoutRefresh = false;
            if (!this.fullScreen)
            {
                return;
            }

            this.changingWindowBounds = true;
            try
            {
                ApplyFullscreenLayout(Win32FullscreenLayout.Capture(WindowHandle, this.fullscreenDisplayName, this.graphicsBackend.RequiresCompositedFullscreen));
            }
            finally
            {
                this.changingWindowBounds = false;
            }

            ApplyClientSizeChange();
        }

        public void ToggleFullScreen()
        {
            SetFullScreen(!this.fullScreen);
        }

        public void SetIcon(string name)
        {
            if (WindowHandle == IntPtr.Zero || string.IsNullOrEmpty(name))
            {
                return;
            }

            byte[] iconData = ReadIconResource(name);
            if (iconData == null)
            {
                return;
            }

            IntPtr newLargeIcon = CreateIcon(iconData, Win32Native.GetSystemMetrics(Win32Native.SM_CXICON), Win32Native.GetSystemMetrics(Win32Native.SM_CYICON));
            IntPtr newSmallIcon = CreateIcon(iconData, Win32Native.GetSystemMetrics(Win32Native.SM_CXSMICON), Win32Native.GetSystemMetrics(Win32Native.SM_CYSMICON));
            ReplaceWindowIcon(Win32Native.ICON_BIG, newLargeIcon, ref this.largeIcon);
            ReplaceWindowIcon(Win32Native.ICON_SMALL, newSmallIcon, ref this.smallIcon);
            SetWindowTitle();
        }

        public void ShowMessageBox(string title, string message)
        {
            Win32Native.MessageBox(WindowHandle, message, title, 0x00000010);
        }

        public void Present()
        {
            long start = Stopwatch.GetTimestamp();
            this.graphicsBackend?.Present();
            runtime?.Presentation.Submitted(start);
        }

        public void SetCursor(CursorRequest request)
        {
            ReadOnlyMemory<byte> pngBytes = request.Png;
            int width = request.Width, height = request.Height;
            MouseCursorType cursorType = request.Type;
            if (!IsGraphicsThread)
            {
                InvokeOnGraphicsThread(() => SetCursor(request));
                return;
            }

            if (pngBytes.IsEmpty)
            {
                int systemCursor = cursorType switch
                {
                    MouseCursorType.Link => Win32Native.IDC_HAND,
                    MouseCursorType.Text => Win32Native.IDC_IBEAM,
                    _ => Win32Native.IDC_ARROW
                };
                // LoadCursor 返回系统共享句柄，不放入需要 DestroyCursor 的自定义缓存。
                this.customCursor = Win32Native.LoadCursor(IntPtr.Zero, new IntPtr(systemCursor));
                if (this.mouseTracking)
                {
                    Win32Native.SetCursor(this.customCursor);
                }

                return;
            }

            if (width <= 0 || height <= 0)
            {
                return;
            }

            int hotSpotX = request.HotSpotX, hotSpotY = request.HotSpotY;
            (ReadOnlyMemory<byte> PngBytes, int Width, int Height, int HotSpotX, int HotSpotY) key = (pngBytes, width, height, hotSpotX, hotSpotY);
            if (!this.cursorCache.TryGetValue(key, out IntPtr cursor))
            {
                if (!ImagePixels.TryDecode(pngBytes, out int sourceWidth, out int sourceHeight, out int[] pixels, out _))
                {
                    return;
                }

                cursor = CreateCursor(pixels, sourceWidth, sourceHeight, width, height, hotSpotX, hotSpotY);
                if (cursor == IntPtr.Zero)
                {
                    return;
                }

                this.cursorCache.Add(key, cursor);
            }

            this.customCursor = cursor;
            if (this.mouseTracking)
            {
                Win32Native.SetCursor(this.customCursor);
            }
        }

        private static unsafe IntPtr CreateCursor(ReadOnlySpan<int> pixels, int sourceWidth, int sourceHeight, int cursorWidth, int cursorHeight, int hotSpotX, int hotSpotY)
        {
            if (sourceWidth <= 0 || sourceHeight <= 0 || cursorWidth <= 0 || cursorHeight <= 0 || hotSpotX < 0 || hotSpotX >= cursorWidth || hotSpotY < 0 || hotSpotY >= cursorHeight || pixels.Length < checked(sourceWidth * sourceHeight))
            {
                return IntPtr.Zero;
            }

            IntPtr colorBitmap = CreateCursorBitmap(cursorWidth, cursorHeight, 32, out IntPtr colorBits);
            if (colorBitmap == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            IntPtr maskBitmap = IntPtr.Zero;
            try
            {
                Span<byte> color = new((void*)colorBits, checked(cursorWidth * cursorHeight * 4));
                WriteScaledCursorBgra(pixels, sourceWidth, sourceHeight, cursorWidth, cursorHeight, color);
                maskBitmap = CreateCursorBitmap(cursorWidth, cursorHeight, 1, out IntPtr maskBits);
                if (maskBitmap == IntPtr.Zero)
                {
                    return IntPtr.Zero;
                }

                int maskStride = checked(((cursorWidth + 31) / 32) * 4);
                new Span<byte>((void*)maskBits, checked(maskStride * cursorHeight)).Clear();
                Win32Native.ICONINFO iconInfo = new()
                {
                    fIcon = false,
                    xHotspot = (uint)hotSpotX,
                    yHotspot = (uint)hotSpotY,
                    hbmMask = maskBitmap,
                    hbmColor = colorBitmap
                };
                return Win32Native.CreateIconIndirect(ref iconInfo);
            }
            finally
            {
                if (maskBitmap != IntPtr.Zero)
                {
                    Win32Native.DeleteObject(maskBitmap);
                }

                Win32Native.DeleteObject(colorBitmap);
            }
        }

        private static IntPtr CreateCursorBitmap(int width, int height, ushort bitCount, out IntPtr bits)
        {
            Win32Native.BITMAPINFO bitmapInfo = new()
            {
                bmiHeader = new Win32Native.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<Win32Native.BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height,
                    biPlanes = 1,
                    biBitCount = bitCount,
                    biCompression = Win32Native.BI_RGB
                }
            };
            return Win32Native.CreateDIBSection(IntPtr.Zero, ref bitmapInfo, Win32Native.DIB_RGB_COLORS, out bits, IntPtr.Zero, 0);
        }

        private static void WriteScaledCursorBgra(ReadOnlySpan<int> pixels, int sourceWidth, int sourceHeight, int cursorWidth, int cursorHeight, Span<byte> destination)
        {
            for (int y = 0; y < cursorHeight; y++)
            {
                int sourcePixelY = y * sourceHeight / cursorHeight;
                for (int x = 0; x < cursorWidth; x++)
                {
                    int sourcePixelX = x * sourceWidth / cursorWidth;
                    int pixel = pixels[sourcePixelY * sourceWidth + sourcePixelX];
                    int offset = (y * cursorWidth + x) * 4;
                    destination[offset] = (byte)(pixel >> 16);
                    destination[offset + 1] = (byte)(pixel >> 8);
                    destination[offset + 2] = (byte)pixel;
                    destination[offset + 3] = (byte)(pixel >> 24);
                }
            }
        }

        public void InvokeOnGraphicsThread(Action action) => this.loop.Invoke(action);

        public T InvokeOnGraphicsThread<T>(Func<T> action) => this.loop.Invoke(action);

        public void InvokeOnRenderThread(Action action)
        {
            InvokeOnGraphicsThread(action);
        }

        public T InvokeOnRenderThread<T>(Func<T> action)
        {
            return InvokeOnGraphicsThread(action);
        }

        private void SetWindowTitle()
        {
            if (WindowHandle != IntPtr.Zero)
            {
                Win32Native.SetWindowText(WindowHandle, GetWindowTitle());
            }
        }

        private string GetWindowTitle()
        {
            if (this.graphicsBackend == null)
            {
                return Options.Title;
            }

            return $"{Options.Title} - {this.graphicsBackend.Name}";
        }

        private static byte[] ReadIconResource(string name)
        {
            string resourceName = name + ".ico";
            using Stream stream = Assembly.GetEntryAssembly()?.GetManifestResourceStream(resourceName)
                ?? Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            if (stream == null)
            {
                return null;
            }

            using MemoryStream memoryStream = new();
            stream.CopyTo(memoryStream);
            return memoryStream.ToArray();
        }

        private void ReplaceWindowIcon(int iconType, IntPtr newIcon, ref IntPtr currentIcon)
        {
            if (newIcon == IntPtr.Zero)
            {
                return;
            }

            Win32Native.SendMessage(WindowHandle, Win32Native.WM_SETICON, new IntPtr(iconType), newIcon);
            DestroyIcon(ref currentIcon);
            currentIcon = newIcon;
        }

        private void ApplyWindowIcons()
        {
            // 启动即全屏时，恢复标题栏后直接重设相同句柄不会刷新图标缓存。
            // 先清除小图标关联，再恢复仍由本窗口持有的句柄。
            if (this.largeIcon != IntPtr.Zero)
            {
                Win32Native.SendMessage(WindowHandle, Win32Native.WM_SETICON, new IntPtr(Win32Native.ICON_BIG), this.largeIcon);
            }

            if (this.smallIcon != IntPtr.Zero)
            {
                Win32Native.SendMessage(WindowHandle, Win32Native.WM_SETICON, new IntPtr(Win32Native.ICON_SMALL), IntPtr.Zero);
                Win32Native.SendMessage(WindowHandle, Win32Native.WM_SETICON, new IntPtr(Win32Native.ICON_SMALL), this.smallIcon);
            }
        }

        private static IntPtr CreateIcon(byte[] iconData, int desiredWidth, int desiredHeight)
        {
            if (!TrySelectIconImage(iconData, desiredWidth, desiredHeight, out int offset, out int size))
            {
                return IntPtr.Zero;
            }

            byte[] imageData = new byte[size];
            System.Buffer.BlockCopy(iconData, offset, imageData, 0, size);
            return Win32Native.CreateIconFromResourceEx(imageData, (uint)imageData.Length, true, Win32Native.RT_ICON_VERSION, desiredWidth, desiredHeight, 0);
        }

        private static bool TrySelectIconImage(byte[] iconData, int desiredWidth, int desiredHeight, out int selectedOffset, out int selectedSize)
        {
            selectedOffset = 0;
            selectedSize = 0;
            if (iconData == null || iconData.Length < 6)
            {
                return false;
            }

            ReadOnlySpan<byte> data = iconData;
            ushort reserved = BinaryPrimitives.ReadUInt16LittleEndian(data[..2]);
            ushort type = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(2, 2));
            ushort count = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(4, 2));
            if (reserved != 0 || type != 1 || count == 0 || data.Length < 6 + count * 16)
            {
                return false;
            }

            int bestScore = int.MaxValue;
            int bestBitCount = -1;
            int bestArea = -1;
            for (int i = 0; i < count; i++)
            {
                int entryOffset = 6 + i * 16;
                int width = data[entryOffset] == 0 ? 256 : data[entryOffset];
                int height = data[entryOffset + 1] == 0 ? 256 : data[entryOffset + 1];
                int bitCount = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(entryOffset + 6, 2));
                int bytesInResource = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(entryOffset + 8, 4)));
                int imageOffset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(entryOffset + 12, 4)));
                if (bytesInResource <= 0 || imageOffset < 0 || imageOffset > data.Length - bytesInResource)
                {
                    continue;
                }

                int score = Math.Abs(width - desiredWidth) + Math.Abs(height - desiredHeight);
                int area = width * height;
                if (score < bestScore || score == bestScore && bitCount > bestBitCount || score == bestScore && bitCount == bestBitCount && area > bestArea)
                {
                    bestScore = score;
                    bestBitCount = bitCount;
                    bestArea = area;
                    selectedOffset = imageOffset;
                    selectedSize = bytesInResource;
                }
            }

            return selectedSize > 0;
        }

        private static void DestroyIcon(ref IntPtr icon)
        {
            if (icon != IntPtr.Zero)
            {
                Win32Native.DestroyIcon(icon);
                icon = IntPtr.Zero;
            }
        }

        private static void DestroyCursor(ref IntPtr cursor)
        {
            if (cursor != IntPtr.Zero)
            {
                Win32Native.DestroyCursor(cursor);
                cursor = IntPtr.Zero;
            }
        }

        internal void PrepareSoftwareWindow()
        {
            if (this.runtime != null || this.graphicsBackend != null || this.windowShown)
            {
                throw new InvalidOperationException("A software presentation window can only be prepared during startup.");
            }

            IntPtr dc = Win32Native.GetDC(WindowHandle);
            if (dc == IntPtr.Zero)
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }

            bool hasPixelFormat;
            try
            {
                hasPixelFormat = Win32Native.GetPixelFormat(dc) != 0;
            }
            finally
            {
                Win32Native.ReleaseDC(WindowHandle, dc);
            }

            if (!hasPixelFormat)
            {
                return;
            }

            // SetPixelFormat cannot be undone. A failed WGL setup can leave a double-buffered
            // DC that does not support GDI. No input/game runtime has been attached yet.
            TextInputHandler.Dispose();
            IntPtr previousWindow = WindowHandle;
            WindowHandle = IntPtr.Zero; // Ignore the old window's WM_DESTROY; it must not post WM_QUIT.
            if (!Win32Native.DestroyWindow(previousWindow))
            {
                int error = Marshal.GetLastWin32Error();
                WindowHandle = previousWindow;
                TextInputHandler.InitializeWindowContext();
                throw new System.ComponentModel.Win32Exception(error);
            }

            CreateWindow();
            TextInputHandler.InitializeWindowContext();
        }

        private void CreateWindow()
        {
            string className = this.windowClassName;
            IntPtr instance = Win32Native.GetModuleHandle(null);
            Win32Native.WNDCLASSEX windowClass = new()
            {
                cbSize = (uint)Marshal.SizeOf<Win32Native.WNDCLASSEX>(),
                style = Win32Native.CS_OWNDC,
                lpfnWndProc = this.windowProcedure,
                hInstance = instance,
                hCursor = Win32Native.LoadCursor(IntPtr.Zero, new IntPtr(Win32Native.IDC_ARROW)),
                lpszClassName = className
            };
            if (!this.windowClassRegistered)
            {
                if (Win32Native.RegisterClassEx(ref windowClass) == 0)
                {
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                }

                this.windowClassRegistered = true;
            }

            var target = Options.StartupDisplayName == null ? default :
                Win32FullscreenLayout.FindByName(Win32FullscreenLayout.Enumerate(), Options.StartupDisplayName);
            Win32Native.GetWindowDpi(IntPtr.Zero, out uint dpiX, out uint dpiY, target.Handle);
            Win32Native.RECT rect = new()
            {
                right = Win32Native.ScaleForDpi(InitialWidth, dpiX),
                bottom = Win32Native.ScaleForDpi(InitialHeight, dpiY)
            };
            Win32Native.AdjustWindowRectForDpi(ref rect, Win32Native.WS_OVERLAPPEDWINDOW, false, 0, dpiX);
            int x = Win32Native.CW_USEDEFAULT, y = Win32Native.CW_USEDEFAULT;
            if (target.Handle != IntPtr.Zero)
            {
                var work = target.Info.rcWork;
                var centered = new Win32Native.RECT
                {
                    left = work.left + (work.Width - rect.Width) / 2,
                    top = work.top + (work.Height - rect.Height) / 2
                };
                rect = FitWindowToWorkArea(centered, rect.Width, rect.Height, work);
                x = rect.left;
                y = rect.top;
            }
            WindowHandle = Win32Native.CreateWindowEx(0, className, Options.Title, Win32Native.WS_OVERLAPPEDWINDOW | WindowClippingStyle, x, y, rect.Width, rect.Height, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            if (WindowHandle == IntPtr.Zero)
            {
                throw new InvalidOperationException("Win32 window creation failed.");
            }

            UpdateWindowAppearance();
            if (this.largeIcon == IntPtr.Zero && this.smallIcon == IntPtr.Zero)
            {
                SetIcon("WindEngine.AppIcon");
            }
            else
            {
                ApplyWindowIcons();
            }

            RefreshClientSize();
            if (!this.useTouchPointerMessages) RegisterTouchWindow();
        }

        public bool SetWindowAppearance(WindowsWindowAppearance appearance)
        {
            WindowAppearance = appearance ?? throw new ArgumentNullException(nameof(appearance));
            return UpdateWindowAppearance();
        }

        private bool UpdateWindowAppearance()
        {
            if (WindowHandle == IntPtr.Zero || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            {
                return false;
            }

            bool applied = Win32WindowAppearance.Apply(WindowHandle, WindowAppearance);
            if (this.windowShown)
            {
                Win32Native.SetWindowPos(WindowHandle, IntPtr.Zero, 0, 0, 0, 0,
                    Win32Native.SWP_FRAMECHANGED | Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOZORDER | Win32Native.SWP_NOACTIVATE);
            }
            return applied;
        }

        private int GetWindowStyleForCurrentVisibility(int style)
        {
            // WGL 要求裁剪兄弟和子窗口；切换为 WS_POPUP 时也不能丢失这些标志。
            style |= WindowClippingStyle;
            return this.windowShown ? style | Win32Native.WS_VISIBLE : style & ~Win32Native.WS_VISIBLE;
        }

        private void ShowInitializedWindow()
        {
            ApplyPendingClientSizeReset();
            if (runtime.Tick(TimeSpan.Zero)) Present();
            this.windowShown = true;
            Win32Native.ShowWindow(WindowHandle, Win32Native.SW_SHOW);
            Win32Native.UpdateWindow(WindowHandle);
            runtime.Presentation.VisibilityChanged();
        }

        private void HandleDpiChanged(IntPtr suggestedRectPointer)
        {
            if (suggestedRectPointer != IntPtr.Zero && !this.fullScreen && !this.changingWindowBounds)
            {
                Win32Native.RECT suggestedRect = Marshal.PtrToStructure<Win32Native.RECT>(suggestedRectPointer);
                this.changingWindowBounds = true;
                try
                {
                    Win32Native.SetWindowPos(WindowHandle, Win32Native.HWND_TOP, suggestedRect.left, suggestedRect.top, Math.Max(1, suggestedRect.Width), Math.Max(1, suggestedRect.Height), Win32Native.SWP_NOACTIVATE | Win32Native.SWP_NOZORDER);
                }
                finally
                {
                    this.changingWindowBounds = false;
                }
            }

            if (!this.changingWindowBounds)
            {
                this.pendingFullscreenLayoutRefresh = this.fullScreen;
                ApplyClientSizeChange();
            }

            this.runtime?.Cursor.Refresh();
        }

        private void PumpMessages()
        {
            while (Win32Native.PeekMessage(out Win32Native.MSG message, IntPtr.Zero, 0, 0, Win32Native.PM_REMOVE))
            {
                if (message.message == 0x0012)
                {
                    RequestExit();
                    continue;
                }

                if (message.message == WmGraphicsWork)
                {
                    // The outer loop pumps once, so self-posting continuations cannot starve frames.
                    continue;
                }

                Win32Native.TranslateMessage(ref message);
                Win32Native.DispatchMessage(ref message);
            }
        }

        private void WakeLoop()
        {
            this.loopWake.Set();
            if (!this.disposed && WindowHandle != IntPtr.Zero)
            {
                Win32Native.PostMessage(WindowHandle, WmGraphicsWork, IntPtr.Zero, IntPtr.Zero);
            }
        }

        private void RegisterTouchWindow()
        {
            try
            {
                this.touchWindowRegistered = Win32Native.RegisterTouchWindow(WindowHandle, 0);
            }
            catch (EntryPointNotFoundException)
            {
                this.touchWindowRegistered = false;
            }
        }

        private IntPtr WndProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
        {
            if (Win32Notifications.HandleBalloonClick(hwnd, message, wParam, lParam)) return IntPtr.Zero;
            if (WindowHandle == hwnd)
            {
                if (message == Win32Native.WM_GETOBJECT && unchecked((int)lParam) == -25 && this.accessibility != null && !this.disposed)
                {
                    // UiaRootObjectId. Leave other object IDs to the normal window procedure.
                    var root = this.accessibility.GetRoot(ClientWidth, ClientHeight, this.windowShown && !this.windowMinimized, IsActive);
                    nint provider = root.GetInterface<IRawElementProviderSimple>();
                    try
                    {
                        this.returnedAutomationProvider = true;
                        return UiaNative.UiaReturnRawElementProvider(hwnd, wParam, lParam, provider);
                    }
                    finally { Marshal.Release(provider); }
                }
                if (message == Win32Native.WM_DESTROY && this.returnedAutomationProvider)
                {
                    this.returnedAutomationProvider = false;
                    UiaNative.UiaReturnRawElementProvider(hwnd, 0, 0, 0);
                }
                if (message == Win32Native.WM_TABLET_QUERYSYSTEMGESTURESTATUS && (this.useTouchPointerMessages || this.touchWindowRegistered))
                {
                    // 触摸长按由引擎处理，关闭系统的长按转右键手势。
                    return new IntPtr(Win32Native.TABLET_DISABLE_PRESSANDHOLD);
                }

                if (HandleWindowMessage(message, wParam, lParam))
                {
                    return message == Win32Native.WM_SETCURSOR ? new IntPtr(1) : IntPtr.Zero;
                }
            }

            return Win32Native.DefWindowProc(hwnd, message, wParam, lParam);
        }

        private bool HandleWindowMessage(uint message, IntPtr wParam, IntPtr lParam)
        {
            switch (message)
            {
                case SdlWindowsDiscovery.DeviceChangeMessage:
                    this.inputSource.OnGamepadDeviceChange(wParam, lParam);
                    return false;
                case Win32Native.WM_SETCURSOR:
                    if (this.customCursor != IntPtr.Zero && ((long)lParam & 0xFFFF) == Win32Native.HTCLIENT)
                    {
                        Win32Native.SetCursor(this.customCursor);
                        return true;
                    }

                    return false;
                case Win32Native.WM_CLOSE:
                    RequestExit();
                    return true;
                case Win32Native.WM_DESTROY:
                    RequestExit();
                    Win32Native.PostQuitMessage(0);
                    return true;
                case Win32Native.WM_SHOWWINDOW:
                    runtime?.Presentation.VisibilityChanged();
                    return false;
                case Win32Native.WM_ACTIVATEAPP:
                    IsActive = wParam != IntPtr.Zero;
                    if (!IsActive)
                    {
                        this.inputSource.OnWindowFocusLost();
                        ReleaseMouseCapture();
                        TextInputHandler.OnWindowFocusLost();
                    }
                    else
                    {
                        this.inputSource.OnWindowFocusGained();
                        TextInputHandler.OnWindowFocusGained();
                    }

                    return false;
                case Win32Native.WM_ENTERSIZEMOVE:
                    this.resizingOrMoving = true;
                    StartSizingFrameTimer();
                    return false;
                case Win32Native.WM_EXITSIZEMOVE:
                    this.resizingOrMoving = false;
                    StopSizingFrameTimer();
                    ApplyClientSizeChange();
                    return false;
                case Win32Native.WM_SETFOCUS:
                    IsActive = true;
                    runtime?.Presentation.VisibilityChanged();
                    this.inputSource.OnWindowFocusGained();
                    TextInputHandler.OnWindowFocusGained();
                    return false;
                case Win32Native.WM_KILLFOCUS:
                    IsActive = false;
                    this.inputSource.OnWindowFocusLost();
                    ReleaseMouseCapture();
                    TextInputHandler.OnWindowFocusLost();
                    return false;
                case Win32Native.WM_SIZE:
                    bool minimized = (int)wParam == Win32Native.SIZE_MINIMIZED;
                    if (minimized != windowMinimized) runtime?.Presentation.ResetTiming(minimized);
                    this.windowMinimized = minimized;
                    if (!this.windowMinimized && !this.changingWindowBounds && (!this.resizingOrMoving || this.graphicsBackend?.RefreshDuringInteractiveResize == true))
                    {
                        ApplyClientSizeChange();
                    }

                    return false;
                case Win32Native.WM_TIMER:
                    if ((int)wParam == SizingFrameTimerId)
                    {
                        DrawSizingFrame();
                        return true;
                    }

                    return false;
                case Win32Native.WM_DPICHANGED:
                    HandleDpiChanged(lParam);
                    return true;
                case Win32Native.WM_DISPLAYCHANGE:
                    runtime?.Presentation.DisplayChanged();
                    this.pendingFullscreenLayoutRefresh = this.fullScreen;
                    return false;
                case Win32Native.WM_MOVE:
                    var monitor = Win32Native.MonitorFromWindow(WindowHandle, Win32Native.MONITOR_DEFAULTTONEAREST);
                    if (monitor != pacingMonitor)
                    {
                        pacingMonitor = monitor;
                        runtime?.Presentation.DisplayChanged();
                    }
                    if (this.fullScreen && !this.changingWindowBounds)
                        this.pendingFullscreenLayoutRefresh = true;
                    return false;
                case Win32Native.WM_SETTINGCHANGE:
                case Win32Native.WM_THEMECHANGED:
                    UpdateWindowAppearance();
                    return false;
                case Win32Native.WM_POINTERDOWN:
                case Win32Native.WM_POINTERUPDATE:
                case Win32Native.WM_POINTERUP:
                case Win32Native.WM_POINTERENTER:
                case Win32Native.WM_POINTERLEAVE:
                case Win32Native.WM_POINTERCAPTURECHANGED:
                case Win32Native.WM_POINTERWHEEL:
                case Win32Native.WM_POINTERHWHEEL:
                    return this.useTouchPointerMessages && HandleTouchPointer(message, wParam, lParam);
                case Win32Native.WM_TOUCH when this.touchWindowRegistered:
                    HandleTouchInput(wParam, lParam);
                    if (!this.inputSource.GetMouseState().AnyButtonPressed) ReleaseMouseCapture();
                    return true;
                case Win32Native.WM_MOUSEMOVE:
                    if (ShouldIgnoreMouseMessage(message))
                    {
                        return true;
                    }

                    this.inputSource.OnMouseMove(lParam);
                    TrackMouseLeave();
                    return false;
                case Win32Native.WM_MOUSELEAVE:
                    this.mouseTracking = false;
                    if (Win32Native.GetCapture() != WindowHandle) this.inputSource.OnWindowLeave();
                    return false;
                case Win32Native.WM_CANCELMODE:
                    this.inputSource.OnWindowLeave();
                    ReleaseMouseCapture();
                    return false;
                case Win32Native.WM_CAPTURECHANGED:
                    this.mouseCaptured = false;
                    this.inputSource.OnWindowLeave();
                    return false;
                case Win32Native.WM_LBUTTONDOWN:
                case Win32Native.WM_LBUTTONUP:
                case Win32Native.WM_RBUTTONDOWN:
                case Win32Native.WM_RBUTTONUP:
                case Win32Native.WM_XBUTTONDOWN:
                case Win32Native.WM_XBUTTONUP:
                case Win32Native.WM_MBUTTONDOWN:
                case Win32Native.WM_MBUTTONUP:
                    if (ShouldIgnoreMouseMessage(message)) return true;
                    MouseButton button = message switch
                    {
                        Win32Native.WM_LBUTTONDOWN or Win32Native.WM_LBUTTONUP => MouseButton.Primary,
                        Win32Native.WM_RBUTTONDOWN or Win32Native.WM_RBUTTONUP => MouseButton.Secondary,
                        Win32Native.WM_XBUTTONDOWN or Win32Native.WM_XBUTTONUP => ((long)wParam >> 16 & 0xffff) == 1 ? MouseButton.XButton1 : MouseButton.XButton2,
                        _ => MouseButton.Middle
                    };
                    bool pressed = message is Win32Native.WM_LBUTTONDOWN or Win32Native.WM_RBUTTONDOWN or Win32Native.WM_MBUTTONDOWN or Win32Native.WM_XBUTTONDOWN;
                    bool wasPressed = this.inputSource.GetMouseState().AnyButtonPressed;
                    this.inputSource.OnMouseButton(lParam, button, pressed);
                    if (pressed && !wasPressed && Win32Native.GetCapture() != WindowHandle)
                    {
                        Win32Native.SetCapture(WindowHandle);
                        this.mouseCaptured = Win32Native.GetCapture() == WindowHandle;
                    }
                    else if (!pressed && !this.inputSource.GetMouseState().AnyButtonPressed) ReleaseMouseCapture();
                    return false;
                case Win32Native.WM_MOUSEHWHEEL:
                case Win32Native.WM_MOUSEWHEEL:
                    if (ShouldIgnoreMouseMessage(message))
                    {
                        return true;
                    }

                    UpdateMousePositionFromScreen(lParam);
                    this.inputSource.OnMouseWheel(wParam, message == Win32Native.WM_MOUSEHWHEEL);
                    return false;
                case Win32Native.WM_KEYDOWN:
                case Win32Native.WM_SYSKEYDOWN:
                    if (!TextInputHandler.IsComposing)
                    {
                        this.inputSource.OnKeyDown((int)wParam, lParam);
                    }

                    return false;
                case Win32Native.WM_KEYUP:
                case Win32Native.WM_SYSKEYUP:
                    this.inputSource.OnKeyUp((int)wParam, lParam);
                    return false;
                case Win32Native.WM_IME_COMPOSITION:
                    runtime?.Input.FlushPendingEvents();
                    return TextInputHandler.OnImeComposition(lParam);
                case Win32Native.WM_IME_STARTCOMPOSITION:
                    runtime?.Input.FlushPendingEvents();
                    TextInputHandler.OnImeCompositionStarted();
                    return false;
                case Win32Native.WM_IME_ENDCOMPOSITION:
                    TextInputHandler.OnImeCompositionEnded();
                    return false;
                case Win32Native.WM_IME_CHAR:
                    runtime?.Input.FlushPendingEvents();
                    TextInputHandler.OnTextInput((char)((long)wParam & 0xFFFF));
                    return true;
                case Win32Native.WM_CHAR:
                    runtime?.Input.FlushPendingEvents();
                    TextInputHandler.OnTextInput((char)(int)wParam);
                    return false;
                default:
                    return false;
            }
        }

        private bool HandleTouchPointer(uint message, IntPtr wParam, IntPtr lParam)
        {
            uint pointerId = (uint)((long)wParam & 0xFFFF);
            bool hasInfo = Win32Native.GetPointerInfo(pointerId, out var pointer);
            uint type = pointer.pointerType;
            bool hasType = hasInfo || Win32Native.GetPointerType(pointerId, out type);
            bool isTouch = hasType ? type == Win32Native.PT_TOUCH : this.inputSource.IsTrackingTouch(pointerId)
                || (Win32Native.GetCurrentInputMessageSource(out var source) && source.deviceType == Win32Native.IMDT_TOUCH);
            if (!isTouch)
            {
                return false;
            }

            if (message is Win32Native.WM_POINTERCAPTURECHANGED or Win32Native.WM_POINTERLEAVE)
            {
                this.inputSource.OnTouchCaptureLost(pointerId);
                return true;
            }

            uint flags = hasInfo ? pointer.pointerFlags : (uint)(((long)wParam >> 16) & 0xFFFF);
            InputTouchState? state = message switch
            {
                _ when (flags & Win32Native.POINTER_FLAG_CANCELED) != 0 => InputTouchState.Invalid,
                Win32Native.WM_POINTERDOWN => InputTouchState.Pressed,
                Win32Native.WM_POINTERUP => InputTouchState.Released,
                Win32Native.WM_POINTERUPDATE when (flags & Win32Native.POINTER_FLAG_INCONTACT) != 0 => InputTouchState.Moved,
                _ => null
            };
            if (state is { } touchState)
            {
                var point = hasInfo ? pointer.ptPixelLocation : new Win32Native.POINT
                {
                    x = Win32InputSource.GetSignedLowWord(lParam),
                    y = Win32InputSource.GetSignedHighWord(lParam)
                };
                this.inputSource.OnTouchContact(WindowHandle, pointerId, point, touchState);
                if (!this.inputSource.GetMouseState().AnyButtonPressed) ReleaseMouseCapture();
            }

            // 整条触摸指针序列在窗口内处理，避免 DefWindowProc 将它转换为鼠标输入。
            return true;
        }

        private void HandleTouchInput(IntPtr wParam, IntPtr lParam)
        {
            int touchInputCount = unchecked((ushort)((long)wParam & 0xFFFF));
            if (touchInputCount <= 0)
            {
                CloseTouchInputHandle(lParam);
                return;
            }

            Win32Native.TOUCHINPUT[] touchInputs = new Win32Native.TOUCHINPUT[touchInputCount];
            try
            {
                if (Win32Native.GetTouchInputInfo(lParam, (uint)touchInputs.Length, touchInputs, Marshal.SizeOf<Win32Native.TOUCHINPUT>()))
                {
                    this.inputSource.OnTouchInput(WindowHandle, touchInputs);
                }
            }
            finally
            {
                CloseTouchInputHandle(lParam);
            }
        }

        private static void CloseTouchInputHandle(IntPtr touchInputHandle)
        {
            if (touchInputHandle != IntPtr.Zero)
            {
                Win32Native.CloseTouchInputHandle(touchInputHandle);
            }
        }

        private bool ShouldIgnoreMouseMessage(uint message)
        {
            if (!this.useTouchPointerMessages && !this.touchWindowRegistered)
            {
                return false;
            }

            uint extraInfo = unchecked((uint)Win32Native.GetMessageExtraInfo().ToInt64());
            // 签名同时用于笔和触摸；只有 0x80 标志表示触摸生成的兼容鼠标消息。
            if ((extraInfo & Win32Native.MI_WP_SIGNATURE_MASK) == Win32Native.MI_WP_SIGNATURE && (extraInfo & 0x80) != 0)
            {
                return true;
            }

            // 系统可能在触摸过程中发送无设备来源的光标刷新消息，不能让它取消触摸。
            return this.useTouchPointerMessages && Win32Native.GetCurrentInputMessageSource(out var source)
                && (source.deviceType == Win32Native.IMDT_TOUCH
                    || (message == Win32Native.WM_MOUSEMOVE && this.inputSource.HasActiveTouches
                        && source.deviceType == Win32Native.IMDT_UNAVAILABLE && source.originId == Win32Native.IMO_SYSTEM));
        }

        private void ReleaseMouseCapture()
        {
            if (!this.mouseCaptured) return;
            this.mouseCaptured = false;
            if (WindowHandle != IntPtr.Zero && Win32Native.GetCapture() == WindowHandle) Win32Native.ReleaseCapture();
        }

        private void TrackMouseLeave()
        {
            if (this.mouseTracking || WindowHandle == IntPtr.Zero)
            {
                return;
            }

            Win32Native.TRACKMOUSEEVENT track = new()
            {
                cbSize = (uint)Marshal.SizeOf<Win32Native.TRACKMOUSEEVENT>(),
                dwFlags = Win32Native.TME_LEAVE,
                hwndTrack = WindowHandle
            };
            this.mouseTracking = Win32Native.TrackMouseEvent(ref track);
        }

        private void UpdateMousePositionFromScreen(IntPtr lParam)
        {
            if (WindowHandle == IntPtr.Zero)
            {
                return;
            }

            Win32Native.POINT point = new()
            {
                x = Win32InputSource.GetSignedLowWord(lParam),
                y = Win32InputSource.GetSignedHighWord(lParam)
            };
            if (Win32Native.ScreenToClient(WindowHandle, ref point))
            {
                this.inputSource.SetMousePosition(point.x, point.y);
            }
        }

        private void StartSizingFrameTimer()
        {
            if (this.sizingFrameTimerActive || WindowHandle == IntPtr.Zero)
            {
                return;
            }

            UIntPtr timerId = Win32Native.SetTimer(WindowHandle, new UIntPtr(SizingFrameTimerId), (uint)(runtime?.Presentation.Enabled == true ? 1 : Math.Max(1, 1000 / (FramePacing.MaxFramesPerSecond > 0 ? FramePacing.MaxFramesPerSecond : 60))), IntPtr.Zero);
            this.sizingFrameTimerActive = timerId != UIntPtr.Zero;
        }

        private void StopSizingFrameTimer()
        {
            if (!this.sizingFrameTimerActive || WindowHandle == IntPtr.Zero)
            {
                this.sizingFrameTimerActive = false;
                return;
            }

            Win32Native.KillTimer(WindowHandle, new UIntPtr(SizingFrameTimerId));
            this.sizingFrameTimerActive = false;
        }

        private void DrawSizingFrame()
        {
            if (this.disposed || this.exitRequested || this.runtime == null || this.graphicsBackend == null || !frames.IsRunning || runtime.ExitRequested || loop.InCallback || loop.IsPumping)
            {
                return;
            }

            loop.Pump();
            if (!runtime.ExitRequested) UpdateAndDraw();
        }

        private void ApplyClientSizeChange()
        {
            if (!RefreshClientSize())
            {
                return;
            }

            this.clientBoundsChanged = true;
            this.pendingClientSizeReset = true;
        }

        private bool RefreshClientSize()
        {
            if (WindowHandle == IntPtr.Zero || !Win32Native.GetClientRect(WindowHandle, out Win32Native.RECT rect))
            {
                return false;
            }

            int clientWidth = Math.Max(1, rect.Width);
            int clientHeight = Math.Max(1, rect.Height);
            if (this.compositedFullscreenLayout is Win32FullscreenLayout layout)
            {
                // 窗口区域外的兼容像素不参与游戏缩放、截图或输入坐标换算。
                clientWidth = Math.Min(clientWidth, layout.Bounds.Width);
                clientHeight = Math.Min(clientHeight, layout.Bounds.Height);
            }

            bool changed = clientWidth != ClientWidth || clientHeight != ClientHeight;
            ClientWidth = clientWidth;
            ClientHeight = clientHeight;
            this.inputSource.SetTouchDisplaySize(ClientWidth, ClientHeight);
            return changed;
        }

        private void UpdateAndDraw()
        {
            if (this.runtime == null)
            {
                return;
            }

            var d9 = graphicsBackend?.GraphicsDriver as WindEngine.Graphics.Direct3D9.D3D9GraphicsDriver;
            if (d9 != null && !d9.TryRecoverDevice())
            {
                frames.Sample();
                runtime.Presentation.ResetTiming(suspended: true);
                return;
            }
            try { DrawReadyFrame(); }
            catch (Exception error) when (d9?.HandleDeviceLoss(error) == true) { }
        }

        private void DrawReadyFrame()
        {
            RefreshFullscreenLayout();
            ApplyPendingClientSizeReset();
            TimeSpan elapsed = frames.Sample();
            this.runtime.SetActive(IsActive && !windowMinimized);
            this.inputSource.SetReady(true);
            if (this.windowMinimized)
            {
                this.accessibility?.Update(ClientWidth, ClientHeight, false, false);
                return;
            }

            if (this.clientBoundsChanged)
            {
                this.runtime.Resize(ClientWidth, ClientHeight, Options.Width, Options.Height);
                this.clientBoundsChanged = false;
            }

            bool drawn = runtime.TickAfterPump(elapsed);
            if (runtime.IsDisposed) return;
            this.accessibility?.Update(ClientWidth, ClientHeight, this.windowShown, IsActive);
            if (drawn || (!runtime.Presentation.Enabled && !runtime.ExitRequested)) Present();
        }

        private void ApplyPendingClientSizeReset()
        {
            if (!this.pendingClientSizeReset)
            {
                return;
            }

            this.pendingClientSizeReset = false;
            this.graphicsBackend?.OnClientSizeChanged();
        }

        public void Dispose()
        {
            loop.VerifyAccess();
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            DisposalBatch cleanup = new();
            cleanup.Dispose(this.accessibility);
            cleanup.Run(() => this.runtime?.Dispose());
            cleanup.Run(() => dynamicRefresh?.SetBoost(false));
            cleanup.Dispose(this.loop);
            cleanup.Dispose(this.loopWake);
            cleanup.Run(() => this.audio?.Dispose());
            cleanup.Run(() => this.inputSource.Dispose());
            cleanup.Run(() => this.graphicsBackend?.Dispose());
            cleanup.Run(() => TextInputHandler.Dispose());
            cleanup.Run(() => StopSizingFrameTimer());
            if (WindowHandle != IntPtr.Zero)
            {
                cleanup.Run(() => Win32Native.DestroyWindow(WindowHandle));
                WindowHandle = IntPtr.Zero;
            }

            cleanup.Run(() => DestroyIcon(ref this.largeIcon));
            cleanup.Run(() => DestroyIcon(ref this.smallIcon));
            foreach (IntPtr cachedCursor in this.cursorCache.Values)
            {
                IntPtr cursor = cachedCursor;
                cleanup.Run(() => DestroyCursor(ref cursor));
            }

            cleanup.Run(() => this.cursorCache.Clear());
            this.customCursor = IntPtr.Zero;
            if (this.windowClassRegistered)
            {
                cleanup.Run(() => Win32Native.UnregisterClass(this.windowClassName, Win32Native.GetModuleHandle(null)));
                this.windowClassRegistered = false;
            }

            cleanup.ThrowIfFailed("Platform host cleanup failed.");
        }

    }
}
