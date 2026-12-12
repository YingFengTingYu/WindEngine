using WindEngine.Audio.Devices;
using WindEngine.Audio.Decoding;
using WindEngine.Platforms.SDL.Audio;
using WindEngine.Graphics.Rendering;
#nullable enable annotations
namespace WindEngine.Platforms.SDL
{
    using WindEngine;
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Reflection;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Threading;

    public unsafe sealed class SdlHost : IGraphicsDriverHost, IDisposable
    {
        private int InitialWidth => Options.Width;
        private int InitialHeight => Options.Height;

        private readonly SdlInputSource inputSource = new();
        private readonly Stopwatch stopwatch = new();
        private readonly AppLoop loop = new();
        private readonly AutoResetEvent wakeSignal = new(false);
        private readonly Dictionary<(ReadOnlyMemory<byte> PngBytes, int Width, int Height, int HotSpotX, int HotSpotY), nint> cursorCache = [];
        private bool mouseCaptured;
        private SdlWindow* window;
        private readonly Dictionary<MouseCursorType, nint> systemCursorCache = [];
        private SdlCursor* customCursor;
        private ISdlGraphicsBackend graphicsBackend;
        private App runtime;
        private SdlLinuxAccessibility? linuxAccessibility;
        private SdlWindowsAccessibility? windowsAccessibility;
        private SdlMacAccessibility? macAccessibility;
        private SdlAudioEngine audio;
        private readonly MusicDecoderRegistry musicDecoders;
        private bool disposed;
        private bool sdlInitCalled;
        private bool exitRequested;
        private bool pendingDrawableSizeReset;
        private bool windowMinimized;
        private bool windowShown;
        private double lastFrameSeconds;
        public SdlWindowOptions Options { get; }
        public FramePacingOptions FramePacing { get; }
        public bool VerticalSync => FramePacing.VerticalSync;
        private readonly GameStorage storage;
        public IRegistry Registry { get; }

        public SdlHost(SdlWindowOptions options, SdlGraphicsDrivers drivers = null, IRegistry registry = null, MusicDecoderRegistry musicDecoders = null)
        {
            Options = options ?? throw new ArgumentNullException(nameof(options));
            FramePacing = options.FramePacing ?? new FramePacingOptions();
            FramePacing.Validate();
            if (options.Width < 1 || options.Height < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options));
            }

            if (string.IsNullOrWhiteSpace(options.StorageDirectory))
            {
                throw new ArgumentException("A game-specific storage directory is required.");
            }

            storage = GameStorage.FromRoots(options.StorageDirectory, options.CacheRoot ?? options.StorageDirectory, options.StorageDirectory);
            var user = (DirectoryUserData)storage.UserData;
            DirectoryUserData.ImportFile(Path.Combine(options.StorageDirectory, "settings.json"), Path.Combine(user.DirectoryPath, "settings.json"));
            Registry = registry ?? new UserDataRegistry(user);
            this.musicDecoders = musicDecoders;
            DrawableWidth = options.Width;
            DrawableHeight = options.Height;
            loop.SetWakeCallback(() => wakeSignal.Set());
            TextInputHandler = new SdlTextInputHandler();
            try
            {
                InitializeSdl();
                if (Options.EnableGravity)
                {
                    inputSource.GravityInput = new SdlGravityInput();
                    inputSource.GravityInput.Start();
                }
                graphicsBackend = (drivers ?? SdlGraphicsDrivers.CreateDefault()).Create(this);
                SetWindowTitle();
                inputSource.InitializeGameControllers();
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        private string GetSystemLanguage()
        {
            SdlLocale* locales = SdlNative.GetPreferredLocales();
            if (locales == null) return null;

            try
            {
                string language = Marshal.PtrToStringUTF8((nint)locales->Language);
                string country = Marshal.PtrToStringUTF8((nint)locales->Country);
                return language == null || string.IsNullOrEmpty(country) ? language : language + "-" + country;
            }
            finally
            {
                SdlNative.Free(locales);
            }
        }
        internal SdlWindow* Window => window;
        internal SdlTextInputHandler TextInputHandler { get; }
        public nint WindowHandle => (nint)window;

        public unsafe nint NativeVideoWindowHandle
        {
            get
            {
                if (window == null)
                {
                    return 0;
                }

                SdlSysWmInfo info = default;
                SdlNative.GetVersion(out info.Version);
                if (SdlNative.GetWindowWmInfo(window, ref info) == SdlBool.False)
                {
                    return 0;
                }

                return info.Subsystem switch
                {
                    SdlSysWmType.Windows => info.Info.WindowsHandle,
                    SdlSysWmType.Cocoa => info.Info.CocoaWindow,
                    SdlSysWmType.X11 => (nint)info.Info.X11.Window,
                    SdlSysWmType.Wayland => (nint)info.Info.Wayland.Surface,
                    _ => 0
                };
            }
        }

        public unsafe void GetNativeVideoWindowSize(out int width, out int height)
        {
            width = 0;
            height = 0;
            if (window != null)
            {
                SdlNative.GetWindowSize(window, out width, out height);
            }
        }

        public int BackBufferWidth => DrawableWidth;
        public int BackBufferHeight => DrawableHeight;
        public bool IsRenderThread => loop.CheckAccess();
        public bool IsActive { get; private set; } = true;
        public int DrawableWidth { get; private set; }
        public int DrawableHeight { get; private set; }
        public bool CanToggleFullScreen => true;
        public bool IsFullScreen => window != null && (SdlNative.GetWindowFlags(window) & SdlWindowFlags.Fullscreen) != 0;
        public string GraphicsBackendName => graphicsBackend?.Name ?? "Unknown";
        public int DisplayWidth => GetDisplaySize().Width;
        public int DisplayHeight => GetDisplaySize().Height;

        public void Run(Func<AppHostServices, App> createApp)
        {
            if (runtime != null)
            {
                throw new InvalidOperationException("Host already used.");
            }

            try
            {
                if (Options.EnableAudio)
                {
                    if (SdlNative.InitSubSystem(SdlNative.InitAudio) == 0)
                    {
                        try
                        {
                            audio = new SdlAudioEngine();
                        }
                        catch (InvalidOperationException error)
                        {
                            Trace.WriteLine(error);
                        }
                    }
                    else
                    {
                        Trace.WriteLine("SDL audio initialization failed: " + GetSdlError());
                    }
                }

                var files = new SdlFileDialogs(() => runtime, () => NativeVideoWindowHandle, Options.StorageDirectory);
                runtime = createApp(new AppHostServices(graphicsBackend.GraphicsDriver, inputSource, Registry, SetCursor, TextInputHandler, audio, musicDecoders, loop) { OpenMicrophoneAsync = () => Task.FromResult<IMicrophoneCapture>(new SdlMicrophone()), SystemLanguageProvider = GetSystemLanguage, Speech = new(static () => SpeechDispatcherAccessibility.IsSupported, static _ => SpeechDispatcherAccessibility.GetVoicesAsync(), SpeechDispatcherAccessibility.CreateOutput), Storage = storage, Notifications = SdlNotifications.Create(Options), Interaction = new(files.PickAsync, files.SaveAsync,
                    url => Task.FromResult(SdlNative.OpenUrl(url.AbsoluteUri) == 0),
                    (title, error) =>
                    {
                        ShowMessageBox(title, error.ToString(), SdlMessageBoxFlags.Error);
                        return Task.CompletedTask;
                    }) });
                runtime.Resize(DrawableWidth, DrawableHeight, Options.Width, Options.Height);
                runtime.Initialize();
                if (OperatingSystem.IsLinux()) linuxAccessibility = SdlLinuxAccessibility.TryCreate(runtime, Options.Title);
                if (OperatingSystem.IsWindows()) windowsAccessibility = SdlWindowsAccessibility.TryCreate(this, runtime);
                if (OperatingSystem.IsMacOS()) macAccessibility = SdlMacAccessibility.TryCreate(runtime, NativeVideoWindowHandle);
                ShowInitializedWindow();
                stopwatch.Start();
                lastFrameSeconds = stopwatch.Elapsed.TotalSeconds;
                long nextFrameTicks = stopwatch.ElapsedTicks;
                while (!exitRequested && !runtime.ExitRequested)
                {
                    PumpEvents();
                    loop.Pump();
                    UpdateAndDraw();
                    loop.Pump();
                    long interval = (long)(FramePacing.GetInterval(IsActive && !windowMinimized).TotalSeconds * Stopwatch.Frequency);
                    nextFrameTicks = interval == 0 ? stopwatch.ElapsedTicks : nextFrameTicks + interval;
                    if (stopwatch.ElapsedTicks - nextFrameTicks > interval)
                    {
                        nextFrameTicks = stopwatch.ElapsedTicks;
                    }

                    WaitForNextFrame(nextFrameTicks);
                }
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        public void RequestExit()
        {
            exitRequested = true;
        }

        public void SetPreferredWindowSize(int width, int height)
        {
            if (width <= 0 || height <= 0 || window == null || IsFullScreen)
            {
                return;
            }

            GetWindowScale(out double scaleX, out double scaleY);
            int logicalWidth = Math.Max(1, (int)Math.Round(width / scaleX));
            int logicalHeight = Math.Max(1, (int)Math.Round(height / scaleY));
            SdlNative.SetWindowSize(window, logicalWidth, logicalHeight);
            RefreshDrawableSize();
        }

        public void MatchDpi(int width, int height, out int dpiWidth, out int dpiHeight)
        {
            GetWindowScale(out double scaleX, out double scaleY);
            dpiWidth = Math.Max(1, (int)Math.Round(width * scaleX));
            dpiHeight = Math.Max(1, (int)Math.Round(height * scaleY));
        }

        public void SetFullScreen(bool fullScreen)
        {
            if (window == null || IsFullScreen == fullScreen)
            {
                return;
            }

            // SDL uses the window's display and lets the window manager or compositor place it.
            SdlWindowFlags flags = fullScreen ? SdlWindowFlags.FullscreenDesktop : 0;
            if (SdlNative.SetWindowFullscreen(window, flags) != 0)
            {
                throw new InvalidOperationException("SDL fullscreen change failed: " + GetSdlError());
            }

            RefreshDrawableSize();
        }

        public void ToggleFullScreen()
        {
            SetFullScreen(!IsFullScreen);
        }

        public void InvokeOnRenderThread(Action action) => loop.Invoke(action);

        public T InvokeOnRenderThread<T>(Func<T> action) => loop.Invoke(action);

        private void SetCursor(CursorRequest request)
        {
            ReadOnlyMemory<byte> pngBytes = request.Png;
            int width = request.Width, height = request.Height;
            MouseCursorType cursorType = request.Type;
            if (pngBytes.IsEmpty)
            {
                if (!systemCursorCache.TryGetValue(cursorType, out nint systemCursor))
                {
                    SdlSystemCursor type = cursorType switch
                    {
                        MouseCursorType.Link => SdlSystemCursor.Hand,
                        MouseCursorType.Text => SdlSystemCursor.IBeam,
                        _ => SdlSystemCursor.Arrow
                    };
                    systemCursor = (nint)SdlNative.CreateSystemCursor(type);
                    if (systemCursor == 0)
                    {
                        return;
                    }

                    systemCursorCache.Add(cursorType, systemCursor);
                }

                customCursor = (SdlCursor*)systemCursor;
                SdlNative.SetCursor(customCursor);
                return;
            }

            if (width <= 0 || height <= 0)
            {
                return;
            }

            int hotSpotX = request.HotSpotX, hotSpotY = request.HotSpotY;
            (ReadOnlyMemory<byte> PngBytes, int Width, int Height, int HotSpotX, int HotSpotY) key = (pngBytes, width, height, hotSpotX, hotSpotY);
            if (!cursorCache.TryGetValue(key, out nint cursorHandle))
            {
                if (!TryDecodeImageRgba(pngBytes, width, height, out byte[] rgba, out _))
                {
                    return;
                }

                fixed (byte* data = rgba)
                {
                    SdlSurface* surface = SdlNative.CreateRgbSurfaceWithFormatFrom(data, width, height, 32, checked(width * 4), SdlNative.PixelFormatRgba32);
                    if (surface == null)
                    {
                        return;
                    }

                    SdlCursor* cursor;
                    try
                    {
                        cursor = SdlNative.CreateColorCursor(surface, hotSpotX, hotSpotY);
                    }
                    finally
                    {
                        SdlNative.FreeSurface(surface);
                    }

                    if (cursor == null)
                    {
                        return;
                    }

                    cursorHandle = (nint)cursor;
                    cursorCache.Add(key, cursorHandle);
                }
            }

            customCursor = (SdlCursor*)cursorHandle;
            SdlNative.SetCursor(customCursor);
        }

        public void SetIcon(ReadOnlyMemory<byte> encodedImage, int width, int height)
        {
            if (window == null || !TryDecodeImageRgba(encodedImage, width, height, out byte[] rgba, out _))
            {
                return;
            }

            fixed (byte* data = rgba)
            {
                SdlSurface* surface = SdlNative.CreateRgbSurfaceWithFormatFrom(data, width, height, 32, width * 4, SdlNative.PixelFormatRgba32);
                if (surface == null)
                {
                    return;
                }

                try
                {
                    SdlNative.SetWindowIcon(window, surface);
                }
                finally
                {
                    SdlNative.FreeSurface(surface);
                }
            }
        }

        public void ShowMessageBox(string title, string message, SdlMessageBoxFlags flags)
        {
            SdlNative.ShowSimpleMessageBox(flags, title, message, window);
        }

        internal void CreateGraphicsWindow(SdlWindowFlags graphicsFlags)
        {
            if (window != null)
            {
                throw new InvalidOperationException("The SDL graphics window already exists.");
            }

            SdlWindowFlags flags = SdlWindowFlags.Hidden | SdlWindowFlags.Resizable | SdlWindowFlags.AllowHighDpi | graphicsFlags;
            window = SdlNative.CreateWindow(Options.Title, SdlNative.WindowPositionCentered, SdlNative.WindowPositionCentered, InitialWidth, InitialHeight, flags);
            if (window == null)
            {
                throw new InvalidOperationException("SDL window creation failed: " + GetSdlError());
            }

            windowMinimized = false;
            windowShown = false;
            inputSource.SetWindowSize(InitialWidth, InitialHeight, InitialWidth, InitialHeight);
        }

        internal void DestroyGraphicsWindow()
        {
            if (window != null)
            {
                SdlNative.DestroyWindow(window);
                window = null;
            }

            windowShown = false;
            windowMinimized = false;
        }

        internal void SetDrawableSize(int width, int height)
        {
            if (width <= 0 || height <= 0)
            {
                return;
            }

            DrawableWidth = width;
            DrawableHeight = height;
            UpdateInputDisplaySize();
        }

        internal nint GetOpenGLProcAddress(string name)
        {
            return SdlNative.GlGetProcAddress(name);
        }

        internal string GetSdlError() => SdlNative.GetErrorMessage();

        private void InitializeSdl()
        {
            _ = SdlNative.SetHint("SDL_WINDOWS_DPI_SCALING", "1");
            _ = SdlNative.SetHint("SDL_TOUCH_MOUSE_EVENTS", "0");
            _ = SdlNative.SetHint("SDL_MOUSE_TOUCH_EVENTS", "0");
            _ = SdlNative.SetHint("SDL_IME_SUPPORT_EXTENDED_TEXT", "1");
            _ = SdlNative.SetHint("SDL_IME_SHOW_UI", "1");
            uint requiredFlags = SdlNative.InitVideo | SdlNative.InitEvents | SdlNative.InitGameController;
            int result = SdlNative.Init(requiredFlags);
            sdlInitCalled = true;
            if (result != 0)
            {
                throw new InvalidOperationException("SDL initialization failed: " + GetSdlError());
            }
            SdlNative.StopTextInput();
        }

        private void ShowInitializedWindow()
        {
            if (window == null || windowShown)
            {
                return;
            }

            RefreshDrawableSize();
            SdlNative.ShowWindow(window);
            SdlNative.RaiseWindow(window);
            windowShown = true;
        }

        private void SetWindowTitle()
        {
            if (window != null)
            {
                SdlNative.SetWindowTitle(window, $"{Options.Title} - {GraphicsBackendName}");
            }
        }

        private void PumpEvents()
        {
            SdlEvent sdlEvent = default;
            while (SdlNative.PollEvent(ref sdlEvent) != 0)
            {
                SdlEventType type = sdlEvent.Type;
                switch (type)
                {
                    case SdlEventType.Quit:
                        RequestExit();
                        break;
                    case SdlEventType.Window:
                        HandleWindowEvent(sdlEvent.Window);
                        break;
                    case SdlEventType.KeyDown:
                        if (sdlEvent.Key.Repeat == 0 && !TextInputHandler.IsComposing)
                        {
                            inputSource.OnKeyDown(sdlEvent.Key);
                        }

                        break;
                    case SdlEventType.KeyUp:
                        inputSource.OnKeyUp(sdlEvent.Key);
                        break;
                    case SdlEventType.MouseMotion:
                        inputSource.OnMouseMotion(sdlEvent.Motion);
                        break;
                    case SdlEventType.MouseButtonDown:
                    case SdlEventType.MouseButtonUp:
                        bool wasPressed = inputSource.GetMouseState().AnyButtonPressed;
                        inputSource.OnMouseButton(sdlEvent.Button);
                        bool pressed = inputSource.GetMouseState().AnyButtonPressed;
                        if (pressed && !wasPressed) mouseCaptured = SdlNative.CaptureMouse(SdlBool.True) == 0;
                        else if (!pressed) ReleaseMouseCapture();
                        break;
                    case SdlEventType.MouseWheel:
                        inputSource.OnMouseWheel(sdlEvent.Wheel);
                        break;
                    case SdlEventType.FingerDown:
                    case SdlEventType.FingerMotion:
                    case SdlEventType.FingerUp:
                        inputSource.OnTouchFinger(sdlEvent.TouchFinger, type);
                        if (!inputSource.GetMouseState().AnyButtonPressed) ReleaseMouseCapture();
                        break;
                    case SdlEventType.ControllerDeviceAdded:
                    case SdlEventType.ControllerDeviceRemoved:
                        inputSource.OnControllerDevice(sdlEvent.ControllerDevice, type);
                        break;
                    case SdlEventType.SensorUpdate:
                        inputSource.GravityInput?.Handle(sdlEvent.Sensor, sdlEvent.SensorTimestampUs);
                        break;
                    case SdlEventType.TextInput:
                        DispatchTextInput(sdlEvent.Text);
                        break;
                    case SdlEventType.TextEditing:
                        DispatchTextEditing(sdlEvent.Edit);
                        break;
                    case SdlEventType.TextEditingExt:
                        TextInputHandler.OnExtendedTextComposition(sdlEvent.EditExt);
                        break;
                }
            }
        }

        private void HandleWindowEvent(SdlWindowEvent windowEvent)
        {
            SdlWindowEventId id = windowEvent.Event;
            switch (id)
            {
                case SdlWindowEventId.Resized:
                case SdlWindowEventId.SizeChanged:
                case SdlWindowEventId.DisplayChanged:
                case SdlWindowEventId.Maximized:
                case SdlWindowEventId.Restored:
                    windowMinimized = false;
                    RefreshDrawableSize();
                    break;
                case SdlWindowEventId.Minimized:
                case SdlWindowEventId.Hidden:
                    windowMinimized = true;
                    break;
                case SdlWindowEventId.Shown:
                case SdlWindowEventId.Exposed:
                    windowMinimized = false;
                    RefreshDrawableSize();
                    break;
                case SdlWindowEventId.FocusGained:
                    inputSource.GravityInput?.Start();
                    IsActive = true;
                    TextInputHandler.OnWindowFocusGained();
                    ResetFrameTiming();
                    break;
                case SdlWindowEventId.FocusLost:
                    inputSource.GravityInput?.Stop();
                    IsActive = false;
                    ReleaseMouseCapture();
                    inputSource.OnWindowFocusLost();
                    TextInputHandler.OnWindowFocusLost();
                    break;
                case SdlWindowEventId.Leave:
                    if (!mouseCaptured) inputSource.OnWindowLeave();
                    break;
                case SdlWindowEventId.Close:
                    RequestExit();
                    break;
            }
        }

        private void DispatchTextInput(SdlTextInputEvent textInput)
        {
            string text = DecodeEventText(new ReadOnlySpan<byte>(textInput.Text, 32));
            if (text.Length != 0)
            {
                TextInputHandler.OnTextInput(text);
            }
        }

        private void DispatchTextEditing(SdlTextEditingEvent textEditing)
        {
            string text = DecodeEventText(new ReadOnlySpan<byte>(textEditing.Text, 32));
            TextInputHandler.OnTextComposition(text, textEditing.Start, textEditing.Length);
        }

        private static string DecodeEventText(ReadOnlySpan<byte> buffer)
        {
            int terminator = buffer.IndexOf((byte)0);
            return Encoding.UTF8.GetString(terminator >= 0 ? buffer[..terminator] : buffer);
        }

        private void UpdateAndDraw()
        {
            ApplyPendingDrawableSizeReset();
            double seconds = stopwatch.Elapsed.TotalSeconds;
            double elapsed = Math.Max(0, seconds - lastFrameSeconds);
            lastFrameSeconds = seconds;
            runtime.SetActive(IsActive && !windowMinimized);
            runtime.Tick(TimeSpan.FromSeconds(elapsed));
            UpdateAccessibility();
            if (!windowMinimized)
            {
                graphicsBackend.Present();
            }
        }

        private void UpdateAccessibility()
        {
            bool visible = windowShown && !windowMinimized;
            bool focused = visible && IsActive;
            if (linuxAccessibility != null)
            {
                SdlNative.GetWindowPosition(window, out int x, out int y);
                SdlNative.GetWindowSize(window, out int width, out int height);
                linuxAccessibility.Update(DrawableWidth, DrawableHeight, new Rect(x, y, width, height), visible, focused);
            }
            windowsAccessibility?.Update(DrawableWidth, DrawableHeight, visible, focused);
            if (macAccessibility != null)
            {
                SdlNative.GetWindowSize(window, out int width, out int height);
                macAccessibility.Update(DrawableWidth, DrawableHeight, width, height, visible, focused);
            }
        }

        private void RefreshDrawableSize()
        {
            if (window == null || graphicsBackend == null)
            {
                return;
            }

            graphicsBackend.GetDrawableSize(out int width, out int height);
            if (width <= 0 || height <= 0)
            {
                return;
            }

            bool changed = width != DrawableWidth || height != DrawableHeight;
            SetDrawableSize(width, height);
            if (changed)
            {
                pendingDrawableSizeReset = true;
                runtime?.Cursor.Refresh();
            }
        }

        private void ApplyPendingDrawableSizeReset()
        {
            if (!pendingDrawableSizeReset)
            {
                return;
            }

            pendingDrawableSizeReset = false;
            graphicsBackend.OnDrawableSizeChanged();
            runtime?.Resize(DrawableWidth, DrawableHeight, Options.Width, Options.Height);
        }

        private void UpdateInputDisplaySize()
        {
            if (window == null)
            {
                return;
            }

            int logicalWidth = 0;
            int logicalHeight = 0;
            SdlNative.GetWindowSize(window, out logicalWidth, out logicalHeight);
            inputSource.SetWindowSize(logicalWidth, logicalHeight, DrawableWidth, DrawableHeight);
            TextInputHandler.SetWindowSize(logicalWidth, logicalHeight, DrawableWidth, DrawableHeight);
        }

        private void GetWindowScale(out double scaleX, out double scaleY)
        {
            int logicalWidth = 0;
            int logicalHeight = 0;
            if (window != null)
            {
                SdlNative.GetWindowSize(window, out logicalWidth, out logicalHeight);
            }

            scaleX = logicalWidth > 0 ? (double)DrawableWidth / logicalWidth : 1.0;
            scaleY = logicalHeight > 0 ? (double)DrawableHeight / logicalHeight : 1.0;
            if (scaleX <= 0.0)
            {
                scaleX = 1.0;
            }

            if (scaleY <= 0.0)
            {
                scaleY = 1.0;
            }
        }

        private (int Width, int Height) GetDisplaySize()
        {
            int displayIndex = window == null ? 0 : Math.Max(0, SdlNative.GetWindowDisplayIndex(window));
            if (SdlNative.GetCurrentDisplayMode(displayIndex, out SdlDisplayMode displayMode) == 0 && displayMode.Width > 0 && displayMode.Height > 0)
            {
                GetWindowScale(out double scaleX, out double scaleY);
                return (Math.Max(1, (int)Math.Round(displayMode.Width * scaleX)), Math.Max(1, (int)Math.Round(displayMode.Height * scaleY)));
            }

            return (DrawableWidth, DrawableHeight);
        }

        private void ResetFrameTiming()
        {
            if (!stopwatch.IsRunning)
            {
                return;
            }

            lastFrameSeconds = stopwatch.Elapsed.TotalSeconds;
        }

        private void WaitForNextFrame(long nextFrameTicks)
        {
            while (!exitRequested)
            {
                long remainingTicks = nextFrameTicks - stopwatch.ElapsedTicks;
                if (remainingTicks <= 0)
                {
                    return;
                }

                double remainingMilliseconds = remainingTicks * 1000.0 / Stopwatch.Frequency;
                if (remainingMilliseconds >= 2.0)
                {
                    if (wakeSignal.WaitOne(Math.Max(1, (int)remainingMilliseconds - 1)))
                    {
                        loop.Pump();
                    }
                }
                else if (remainingMilliseconds >= 1.0)
                {
                    System.Threading.Thread.Sleep(1);
                }
                else
                {
                    System.Threading.Thread.Sleep(0);
                }
            }
        }

        private void ReleaseMouseCapture()
        {
            if (!mouseCaptured) return;
            mouseCaptured = false;
            SdlNative.CaptureMouse(SdlBool.False);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            DisposalBatch cleanup = new();
            cleanup.Dispose(linuxAccessibility);
            cleanup.Dispose(windowsAccessibility);
            cleanup.Dispose(macAccessibility);
            cleanup.Run(() => runtime?.Dispose());
            cleanup.Dispose(loop);
            cleanup.Dispose(wakeSignal);
            cleanup.Run(() => graphicsBackend?.Dispose());
            graphicsBackend = null;
            cleanup.Run(() => inputSource.DisposeGameControllers());
            cleanup.Run(() => inputSource.GravityInput?.Stop());
            cleanup.Run(() => TextInputHandler.Dispose());
            foreach (nint cursorHandle in cursorCache.Values)
            {
                cleanup.Run(() => SdlNative.FreeCursor((SdlCursor*)cursorHandle));
            }

            cleanup.Run(() => cursorCache.Clear());
            foreach (nint cursorHandle in systemCursorCache.Values)
            {
                cleanup.Run(() => SdlNative.FreeCursor((SdlCursor*)cursorHandle));
            }

            cleanup.Run(() => systemCursorCache.Clear());
            customCursor = null;
            cleanup.Run(ReleaseMouseCapture);
            cleanup.Run(() => DestroyGraphicsWindow());
            cleanup.Run(() => audio?.Dispose());
            if (sdlInitCalled)
            {
                cleanup.Run(SdlNative.Quit);
            }

            cleanup.ThrowIfFailed("Platform host cleanup failed.");
        }

        private static bool TryDecodeImageRgba(ReadOnlyMemory<byte> encoded, int width, int height, out byte[] rgba, out string error)
        {
            rgba = null;
            error = null;
            try
            {
                StbImageSharp.ImageResult image = StbImageSharp.ImageResult.FromMemory(encoded.ToArray(), StbImageSharp.ColorComponents.RedGreenBlueAlpha);
                if (image.Width != width || image.Height != height)
                {
                    throw new ArgumentException("Cursor/icon dimensions do not match the image.");
                }

                rgba = image.Data;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

    }
}
