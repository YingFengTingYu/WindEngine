namespace WindEngine.Platforms.SDL
{
    using WindEngine;
    using Silk.NET.Core.Native;
    using Silk.NET.SDL;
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

        private readonly Sdl sdl;
        private readonly SdlInputSource inputSource = new();
        private readonly Stopwatch stopwatch = new();
        private readonly AppLoop loop = new();
        private readonly AutoResetEvent wakeSignal = new(false);
        private readonly Dictionary<(ReadOnlyMemory<byte> PngBytes, int Width, int Height, int HotSpotX, int HotSpotY), nint> cursorCache = [];
        private bool mouseCaptured;
        private Window* window;
        private readonly Dictionary<MouseCursorType, nint> systemCursorCache = [];
        private Cursor* customCursor;
        private ISdlGraphicsBackend graphicsBackend;
        private App runtime;
        private SdlAudioEngine audio;
        private readonly MusicDecoderRegistry musicDecoders;
        private bool disposed;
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
            sdl = Sdl.GetApi();
            TextInputHandler = new SdlTextInputHandler(sdl);
            try
            {
                InitializeSdl();
                if (Options.EnableGravity)
                {
                    inputSource.GravityInput = new SdlGravityInput(sdl);
                    inputSource.GravityInput.Start();
                }
                graphicsBackend = (drivers ?? SdlGraphicsDrivers.CreateDefault()).Create(this);
                SetWindowTitle();
                inputSource.InitializeGameControllers(sdl);
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        internal Sdl Sdl => sdl;

        private string GetSystemLanguage()
        {
            Locale* locales = sdl.GetPreferredLocales();
            if (locales == null) return null;

            try
            {
                string language = Marshal.PtrToStringUTF8((nint)locales->Language);
                string country = Marshal.PtrToStringUTF8((nint)locales->Country);
                return language == null || string.IsNullOrEmpty(country) ? language : language + "-" + country;
            }
            finally
            {
                sdl.Free(locales);
            }
        }
        internal Window* Window => window;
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

                SysWMInfo info = default;
                sdl.GetVersion(&info.Version);
                if (!sdl.GetWindowWMInfo(window, &info))
                {
                    return 0;
                }

                return info.Subsystem switch
                {
                    SysWMType.X11 => (nint)info.Info.X11.Window,
                    SysWMType.Wayland => (nint)info.Info.Wayland.Surface,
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
                sdl.GetWindowSize(window, ref width, ref height);
            }
        }

        public int BackBufferWidth => DrawableWidth;
        public int BackBufferHeight => DrawableHeight;
        public bool IsRenderThread => loop.CheckAccess();
        public bool IsActive { get; private set; } = true;
        public int DrawableWidth { get; private set; }
        public int DrawableHeight { get; private set; }
        public bool CanToggleFullScreen => true;
        public bool IsFullScreen => window != null && (sdl.GetWindowFlags(window) & (uint)WindowFlags.Fullscreen) != 0;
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
                    if (sdl.InitSubSystem(Sdl.InitAudio) == 0)
                    {
                        try
                        {
                            audio = new SdlAudioEngine(sdl);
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
                runtime = createApp(new AppHostServices(graphicsBackend.GraphicsDriver, inputSource, Registry, SetCursor, TextInputHandler, audio, musicDecoders, loop) { OpenMicrophoneAsync = () => Task.FromResult<IMicrophoneCapture>(new SdlMicrophone(sdl)), SystemLanguageProvider = GetSystemLanguage, Speech = new(static () => SpeechDispatcherAccessibility.IsSupported, static _ => SpeechDispatcherAccessibility.GetVoicesAsync(), SpeechDispatcherAccessibility.CreateOutput), Storage = storage, Notifications = DesktopNotifications.Create(Options.Title, Options.StorageDirectory, Options.NotificationLaunchArguments), Interaction = new(files.PickAsync, files.SaveAsync,
                    url => Task.FromResult(sdl.OpenURL(url.AbsoluteUri) == 0),
                    (title, error) =>
                    {
                        ShowMessageBox(title, error.ToString(), MessageBoxFlags.Error);
                        return Task.CompletedTask;
                    }) });
                runtime.Resize(DrawableWidth, DrawableHeight, Options.Width, Options.Height);
                runtime.Initialize();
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
            sdl.SetWindowSize(window, logicalWidth, logicalHeight);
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
            uint flags = fullScreen ? (uint)WindowFlags.FullscreenDesktop : 0u;
            if (sdl.SetWindowFullscreen(window, flags) != 0)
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
                    SystemCursor type = cursorType switch
                    {
                        MouseCursorType.Link => SystemCursor.SystemCursorHand,
                        MouseCursorType.Text => SystemCursor.SystemCursorIbeam,
                        _ => SystemCursor.SystemCursorArrow
                    };
                    systemCursor = (nint)sdl.CreateSystemCursor(type);
                    if (systemCursor == 0)
                    {
                        return;
                    }

                    systemCursorCache.Add(cursorType, systemCursor);
                }

                customCursor = (Cursor*)systemCursor;
                sdl.SetCursor(customCursor);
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
                    Surface* surface = sdl.CreateRGBSurfaceWithFormatFrom(data, width, height, 32, checked(width * 4), (uint)PixelFormatEnum.Rgba32);
                    if (surface == null)
                    {
                        return;
                    }

                    Cursor* cursor;
                    try
                    {
                        cursor = sdl.CreateColorCursor(surface, hotSpotX, hotSpotY);
                    }
                    finally
                    {
                        sdl.FreeSurface(surface);
                    }

                    if (cursor == null)
                    {
                        return;
                    }

                    cursorHandle = (nint)cursor;
                    cursorCache.Add(key, cursorHandle);
                }
            }

            customCursor = (Cursor*)cursorHandle;
            sdl.SetCursor(customCursor);
        }

        public void SetIcon(ReadOnlyMemory<byte> encodedImage, int width, int height)
        {
            if (window == null || !TryDecodeImageRgba(encodedImage, width, height, out byte[] rgba, out _))
            {
                return;
            }

            fixed (byte* data = rgba)
            {
                Surface* surface = sdl.CreateRGBSurfaceWithFormatFrom(data, width, height, 32, width * 4, (uint)PixelFormatEnum.Rgba32);
                if (surface == null)
                {
                    return;
                }

                try
                {
                    sdl.SetWindowIcon(window, surface);
                }
                finally
                {
                    sdl.FreeSurface(surface);
                }
            }
        }

        public void ShowMessageBox(string title, string message, MessageBoxFlags flags)
        {
            sdl.ShowSimpleMessageBox((uint)flags, title, message, window);
        }

        internal void CreateGraphicsWindow(WindowFlags graphicsFlags)
        {
            if (window != null)
            {
                throw new InvalidOperationException("The SDL graphics window already exists.");
            }

            WindowFlags flags = WindowFlags.Hidden | WindowFlags.Resizable | WindowFlags.AllowHighdpi | graphicsFlags;
            window = sdl.CreateWindow(Options.Title, Sdl.WindowposCentered, Sdl.WindowposCentered, InitialWidth, InitialHeight, (uint)flags);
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
                sdl.DestroyWindow(window);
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
            return (nint)sdl.GLGetProcAddress(name);
        }

        internal string GetSdlError()
        {
            return GetSdlError(sdl);
        }

        internal static string GetSdlError(Sdl api)
        {
            byte* error = api.GetError();
            return error == null ? string.Empty : SilkMarshal.PtrToString((nint)error) ?? string.Empty;
        }

        private void InitializeSdl()
        {
            _ = sdl.SetHint("SDL_WINDOWS_DPI_SCALING", "1");
            _ = sdl.SetHint("SDL_TOUCH_MOUSE_EVENTS", "0");
            _ = sdl.SetHint("SDL_MOUSE_TOUCH_EVENTS", "0");
            uint requiredFlags = Sdl.InitVideo | Sdl.InitEvents | Sdl.InitGamecontroller;
            if (sdl.Init(requiredFlags) != 0)
            {
                throw new InvalidOperationException("SDL initialization failed: " + GetSdlError());
            }
        }

        private void ShowInitializedWindow()
        {
            if (window == null || windowShown)
            {
                return;
            }

            RefreshDrawableSize();
            sdl.ShowWindow(window);
            sdl.RaiseWindow(window);
            windowShown = true;
        }

        private void SetWindowTitle()
        {
            if (window != null)
            {
                sdl.SetWindowTitle(window, $"{Options.Title} - {GraphicsBackendName}");
            }
        }

        private void PumpEvents()
        {
            Event sdlEvent = default;
            while (sdl.PollEvent(ref sdlEvent) != 0)
            {
                EventType type = (EventType)sdlEvent.Type;
                switch (type)
                {
                    case EventType.Quit:
                        RequestExit();
                        break;
                    case EventType.Windowevent:
                        HandleWindowEvent(sdlEvent.Window);
                        break;
                    case EventType.Keydown:
                        if (sdlEvent.Key.Repeat == 0 && !TextInputHandler.IsComposing)
                        {
                            inputSource.OnKeyDown(sdlEvent.Key);
                        }

                        break;
                    case EventType.Keyup:
                        inputSource.OnKeyUp(sdlEvent.Key);
                        break;
                    case EventType.Mousemotion:
                        inputSource.OnMouseMotion(sdlEvent.Motion);
                        break;
                    case EventType.Mousebuttondown:
                    case EventType.Mousebuttonup:
                        bool wasPressed = inputSource.GetMouseState().AnyButtonPressed;
                        inputSource.OnMouseButton(sdlEvent.Button);
                        bool pressed = inputSource.GetMouseState().AnyButtonPressed;
                        if (pressed && !wasPressed) mouseCaptured = sdl.CaptureMouse(SdlBool.True) == 0;
                        else if (!pressed) ReleaseMouseCapture();
                        break;
                    case EventType.Mousewheel:
                        inputSource.OnMouseWheel(sdlEvent.Wheel);
                        break;
                    case EventType.Fingerdown:
                    case EventType.Fingermotion:
                    case EventType.Fingerup:
                        inputSource.OnTouchFinger(sdlEvent.Tfinger, type);
                        if (!inputSource.GetMouseState().AnyButtonPressed) ReleaseMouseCapture();
                        break;
                    case EventType.Controllerdeviceadded:
                    case EventType.Controllerdeviceremoved:
                        inputSource.OnControllerDevice(sdl, sdlEvent.Cdevice, type);
                        break;
                    case EventType.Sensorupdate:
                        inputSource.GravityInput?.Handle(sdlEvent.Sensor);
                        break;
                    case EventType.Textinput:
                        DispatchTextInput(sdlEvent.Text);
                        break;
                    case EventType.Textediting:
                        DispatchTextEditing(sdlEvent.Edit);
                        break;
                }
            }
        }

        private void HandleWindowEvent(WindowEvent windowEvent)
        {
            WindowEventID id = (WindowEventID)windowEvent.Event;
            switch (id)
            {
                case WindowEventID.Resized:
                case WindowEventID.SizeChanged:
                case WindowEventID.DisplayChanged:
                case WindowEventID.Maximized:
                case WindowEventID.Restored:
                    windowMinimized = false;
                    RefreshDrawableSize();
                    break;
                case WindowEventID.Minimized:
                case WindowEventID.Hidden:
                    windowMinimized = true;
                    break;
                case WindowEventID.Shown:
                case WindowEventID.Exposed:
                    windowMinimized = false;
                    RefreshDrawableSize();
                    break;
                case WindowEventID.FocusGained:
                    inputSource.GravityInput?.Start();
                    IsActive = true;
                    TextInputHandler.OnWindowFocusGained();
                    ResetFrameTiming();
                    break;
                case WindowEventID.FocusLost:
                    inputSource.GravityInput?.Stop();
                    IsActive = false;
                    ReleaseMouseCapture();
                    inputSource.OnWindowFocusLost();
                    TextInputHandler.OnWindowFocusLost();
                    break;
                case WindowEventID.Leave:
                    if (!mouseCaptured) inputSource.OnWindowLeave();
                    break;
                case WindowEventID.Close:
                    RequestExit();
                    break;
            }
        }

        private void DispatchTextInput(TextInputEvent textInput)
        {
            Span<byte> buffer = stackalloc byte[32];
            byte* text = textInput.Text;
            if (text == null)
            {
                return;
            }

            int length = 0;
            while (length < buffer.Length && text[length] != 0)
            {
                buffer[length] = text[length];
                length++;
            }

            if (length > 0)
            {
                TextInputHandler.OnTextInput(Encoding.UTF8.GetString(buffer[..length]));
            }
        }

        private void DispatchTextEditing(TextEditingEvent textEditing)
        {
            Span<byte> buffer = stackalloc byte[32];
            byte* text = textEditing.Text;
            if (text == null)
            {
                return;
            }

            int length = 0;
            while (length < buffer.Length && text[length] != 0)
            {
                buffer[length] = text[length];
                length++;
            }

            TextInputHandler.OnTextComposition(length == 0 ? string.Empty : Encoding.UTF8.GetString(buffer[..length]), textEditing.Start, textEditing.Length);
        }

        private void UpdateAndDraw()
        {
            ApplyPendingDrawableSizeReset();
            double seconds = stopwatch.Elapsed.TotalSeconds;
            double elapsed = Math.Max(0, seconds - lastFrameSeconds);
            lastFrameSeconds = seconds;
            runtime.SetActive(IsActive && !windowMinimized);
            runtime.Tick(TimeSpan.FromSeconds(elapsed));
            if (!windowMinimized)
            {
                graphicsBackend.Present();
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
            sdl.GetWindowSize(window, ref logicalWidth, ref logicalHeight);
            inputSource.SetWindowSize(logicalWidth, logicalHeight, DrawableWidth, DrawableHeight);
        }

        private void GetWindowScale(out double scaleX, out double scaleY)
        {
            int logicalWidth = 0;
            int logicalHeight = 0;
            if (window != null)
            {
                sdl.GetWindowSize(window, ref logicalWidth, ref logicalHeight);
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
            int displayIndex = window == null ? 0 : Math.Max(0, sdl.GetWindowDisplayIndex(window));
            DisplayMode displayMode = default;
            if (sdl.GetCurrentDisplayMode(displayIndex, ref displayMode) == 0 && displayMode.W > 0 && displayMode.H > 0)
            {
                GetWindowScale(out double scaleX, out double scaleY);
                return (Math.Max(1, (int)Math.Round(displayMode.W * scaleX)), Math.Max(1, (int)Math.Round(displayMode.H * scaleY)));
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
            sdl.CaptureMouse(SdlBool.False);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            DisposalBatch cleanup = new();
            cleanup.Run(() => runtime?.Dispose());
            cleanup.Dispose(loop);
            cleanup.Dispose(wakeSignal);
            cleanup.Run(() => graphicsBackend?.Dispose());
            graphicsBackend = null;
            cleanup.Run(() => inputSource.DisposeGameControllers(sdl));
            cleanup.Run(() => inputSource.GravityInput?.Stop());
            cleanup.Run(() => TextInputHandler.Dispose());
            foreach (nint cursorHandle in cursorCache.Values)
            {
                cleanup.Run(() => sdl.FreeCursor((Cursor*)cursorHandle));
            }

            cleanup.Run(() => cursorCache.Clear());
            foreach (nint cursorHandle in systemCursorCache.Values)
            {
                cleanup.Run(() => sdl.FreeCursor((Cursor*)cursorHandle));
            }

            cleanup.Run(() => systemCursorCache.Clear());
            customCursor = null;
            cleanup.Run(ReleaseMouseCapture);
            cleanup.Run(() => DestroyGraphicsWindow());
            cleanup.Run(() => audio?.Dispose());
            cleanup.Run(() => sdl.Quit());
            cleanup.Run(() => sdl.Dispose());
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
