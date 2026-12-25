using SDL;
using static SDL.SDL3;
using static SDL.SDL_EventType;
using WindEngine.Graphics.SDLGPU;
using WindEngine.Hosts.SDL3.Input;
using WindEngine.Input;
using WindEngine.Hosts.SDL3.Platform;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Decoding;
using WindEngine.Hosts.SDL3.Audio;
using WindEngine.Graphics.Rendering;
#nullable enable annotations
namespace WindEngine.Hosts.SDL3
{
    using WindEngine;
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Threading;

    public unsafe sealed class SdlHost : IGraphicsDriverHost, IDisposable
    {
        private int InitialWidth => Options.Width;
        private int InitialHeight => Options.Height;

        private readonly SdlInputSource inputSource = new();
        private readonly DesktopFrameLoop frames = new(TimeProvider.System);
        private readonly AppLoop loop = new();
        private readonly AutoResetEvent wakeSignal = new(false);
        private readonly Dictionary<(ReadOnlyMemory<byte> PngBytes, int Width, int Height, int HotSpotX, int HotSpotY), nint> cursorCache = [];
        private bool mouseCaptured;
        private SDL_Window* window;
        private readonly Dictionary<MouseCursorType, nint> systemCursorCache = [];
        private SdlGpuGraphicsDriver graphicsDriver;
        private Application runtime;
        private SdlLinuxAccessibility? linuxAccessibility;
        private SdlWindowsAccessibility? windowsAccessibility;
        private SdlMacAccessibility? macAccessibility;
        private SdlAudioEngine audio;
        private readonly MusicDecoderRegistry musicDecoders;
        private bool disposed;
        private bool sdlInitCalled;
        private bool started;
        private volatile bool exitRequested;
        private bool pendingDrawableSizeReset;
        private bool windowMinimized;
        private bool windowShown;
        public SdlWindowOptions Options { get; }
        public FramePacingOptions FramePacing { get; }
        public bool VerticalSync => FramePacing.VerticalSync;
        private readonly GameStorage storage;
        public IRegistry Registry { get; }

        public SdlHost(SdlWindowOptions options, IRegistry? registry = null, MusicDecoderRegistry? musicDecoders = null)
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
            Registry = registry ?? new UserDataRegistry(storage.UserData);
            this.musicDecoders = musicDecoders;
            DrawableWidth = options.Width;
            DrawableHeight = options.Height;
            loop.SetWakeCallback(() => wakeSignal.Set());
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux())
            {
                throw new PlatformNotSupportedException("SDL3 requires Windows, macOS or Linux.");
            }

            try
            {
                InitializeSdl();
                if (Options.EnableGravity)
                {
                    inputSource.GravityInput = new SdlGravityInput();
                    inputSource.GravityInput.Start();
                }
                window = SDL_CreateWindow(Options.Title, InitialWidth, InitialHeight,
                    SDL_WindowFlags.SDL_WINDOW_HIDDEN | SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY);
                if (window == null)
                {
                    throw new InvalidOperationException("SDL window creation failed: " + SDL_GetError());
                }

                DesktopAppIcon.Apply(SetIcon);
                TextInputHandler = new SdlTextInputHandler(window);
                RefreshDrawableSize();
                pendingDrawableSizeReset = false;
                graphicsDriver = new SdlGpuGraphicsDriver(this, Options.Backend, Options.DebugGpu);
                SetWindowTitle();
                inputSource.InitializeGameControllers();
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        private static SpeechPlatform CreateSpeech()
        {
            if (OperatingSystem.IsWindows())
            {
                return new(static () => WindowsAccessibilityOutput.IsSupported,
                                static preferred => Task.Run(() => WindowsAccessibilityOutput.GetInstalledVoices(preferred)),
                                static () => new WindowsAccessibilityOutput());
            }

            if (OperatingSystem.IsMacOS())
            {
                return MacSpeech.Create();
            }

            return new(static () => SpeechDispatcherAccessibility.IsSupported,
                            static _ => SpeechDispatcherAccessibility.GetVoicesAsync(), SpeechDispatcherAccessibility.CreateOutput);
        }

        private string GetSystemLanguage()
        {
            int count;
            SDL_Locale** locales = SDL_GetPreferredLocales(&count);
            if (locales == null)
            {
                return null;
            }

            try
            {
                if (count == 0)
                {
                    return null;
                }

                string language = Marshal.PtrToStringUTF8((nint)locales[0]->language);
                string country = Marshal.PtrToStringUTF8((nint)locales[0]->country);
                return language == null || string.IsNullOrEmpty(country) ? language : language + "-" + country;
            }
            finally
            {
                SDL_free(locales);
            }
        }
        internal SDL_Window* Window => window;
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

                SDL_PropertiesID properties = SDL_GetWindowProperties(window);
                if (OperatingSystem.IsWindows())
                {
                    return SDL_GetPointerProperty(properties, SDL_PROP_WINDOW_WIN32_HWND_POINTER, 0);
                }

                if (OperatingSystem.IsMacOS())
                {
                    return SDL_GetPointerProperty(properties, SDL_PROP_WINDOW_COCOA_WINDOW_POINTER, 0);
                }

                nint wayland = SDL_GetPointerProperty(properties, SDL_PROP_WINDOW_WAYLAND_SURFACE_POINTER, 0);
                return wayland != 0 ? wayland : (nint)SDL_GetNumberProperty(properties, SDL_PROP_WINDOW_X11_WINDOW_NUMBER, 0);
            }
        }

        public unsafe void GetNativeVideoWindowSize(out int width, out int height)
        {
            int w = 0, h = 0;
            if (window != null)
            {
                SDL_GetWindowSize(window, &w, &h);
            }

            width = w;
            height = h;
        }

        public int BackBufferWidth => DrawableWidth;
        public int BackBufferHeight => DrawableHeight;
        public bool IsRenderThread => loop.CheckAccess();
        public bool IsActive { get; private set; } = true;
        public int DrawableWidth { get; private set; }
        public int DrawableHeight { get; private set; }
        public bool CanToggleFullScreen => true;
        public bool IsFullScreen => window != null && (SDL_GetWindowFlags(window) & SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0;
        public string GraphicsBackendName => graphicsDriver?.Name ?? "Unknown";
        public int DisplayWidth => GetDisplaySize().Width;
        public int DisplayHeight => GetDisplaySize().Height;

        public void Run(Func<AppHostServices, Application> createApp)
        {
            loop.VerifyAccess();
            ObjectDisposedException.ThrowIf(disposed, this);
            if (started)
            {
                throw new InvalidOperationException("Host already used.");
            }

            started = true;

            try
            {
                if (Options.EnableAudio)
                {
                    if (SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO))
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
                        Trace.WriteLine("SDL audio initialization failed: " + SDL_GetError());
                    }
                }

                var files = new SdlFileDialogs(this, () => runtime);
                runtime = AppHostServices.Create(createApp, new(graphicsDriver, inputSource, Registry, SetCursor)
                {
                    TextInput = TextInputHandler,
                    Audio = audio,
                    MusicDecoders = musicDecoders,
                    Loop = loop,
                    Presentation = PresentationHost.Desktop(FramePacing, null, CurrentRefresh,
                        guardDisplayRate: SDL_GetNumberProperty(SDL_GetWindowProperties(window), SDL_PROP_WINDOW_X11_WINDOW_NUMBER, 0) != 0),
                    OpenMicrophoneAsync = () => Task.FromResult<IMicrophoneCapture>(new SdlMicrophone()),
                    SystemLanguageProvider = GetSystemLanguage,
                    Speech = CreateSpeech(),
                    Storage = storage,
                    Notifications = SdlNotifications.Create(Options),
                    Interaction = new(files.PickAsync, files.SaveAsync,
                        url => Task.FromResult((bool)SDL_OpenURL(url.AbsoluteUri)),
                        (title, error) =>
                        {
                            ShowMessageBox(title, error.ToString(), SDL_MessageBoxFlags.SDL_MESSAGEBOX_ERROR);
                            return Task.CompletedTask;
                        })
                });
                runtime.Resize(DrawableWidth, DrawableHeight, Options.Width, Options.Height);
                runtime.Initialize();
                if (OperatingSystem.IsLinux())
                {
                    linuxAccessibility = SdlLinuxAccessibility.TryCreate(runtime, Options.Title);
                }

                if (OperatingSystem.IsWindows())
                {
                    windowsAccessibility = SdlWindowsAccessibility.TryCreate(this, runtime);
                }

                if (OperatingSystem.IsMacOS())
                {
                    macAccessibility = SdlMacAccessibility.TryCreate(runtime, NativeVideoWindowHandle);
                }

                ShowInitializedWindow();
                frames.Run(runtime, FramePacing, wakeSignal, () => exitRequested,
                    () => IsActive && !windowMinimized, PumpEvents, UpdateAndDraw);
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        public void RequestExit()
        {
            exitRequested = true;
            if (!disposed)
            {
                wakeSignal.Set();
            }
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
            SDL_SetWindowSize(window, logicalWidth, logicalHeight);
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
            if (!SDL_SetWindowFullscreen(window, fullScreen))
            {
                throw new InvalidOperationException("SDL fullscreen change failed: " + SDL_GetError());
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
                    SDL_SystemCursor type = cursorType switch
                    {
                        MouseCursorType.Link => SDL_SystemCursor.SDL_SYSTEM_CURSOR_POINTER,
                        MouseCursorType.Text => SDL_SystemCursor.SDL_SYSTEM_CURSOR_TEXT,
                        _ => SDL_SystemCursor.SDL_SYSTEM_CURSOR_DEFAULT
                    };
                    systemCursor = (nint)SDL_CreateSystemCursor(type);
                    if (systemCursor == 0)
                    {
                        return;
                    }

                    systemCursorCache.Add(cursorType, systemCursor);
                }

                SDL_SetCursor((SDL_Cursor*)systemCursor);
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
                    SDL_Surface* surface = SDL_CreateSurfaceFrom(width, height, SDL_PIXELFORMAT_RGBA32, (nint)data, checked(width * 4));
                    if (surface == null)
                    {
                        return;
                    }

                    SDL_Cursor* cursor;
                    try
                    {
                        cursor = SDL_CreateColorCursor(surface, hotSpotX, hotSpotY);
                    }
                    finally
                    {
                        SDL_DestroySurface(surface);
                    }

                    if (cursor == null)
                    {
                        return;
                    }

                    cursorHandle = (nint)cursor;
                    cursorCache.Add(key, cursorHandle);
                }
            }

            SDL_SetCursor((SDL_Cursor*)cursorHandle);
        }

        public void SetIcon(ReadOnlyMemory<byte> encodedImage, int width, int height)
        {
            if (window == null || !TryDecodeImageRgba(encodedImage, width, height, out byte[] rgba, out _))
            {
                return;
            }

            fixed (byte* data = rgba)
            {
                SDL_Surface* surface = SDL_CreateSurfaceFrom(width, height, SDL_PIXELFORMAT_RGBA32, (nint)data, checked(width * 4));
                if (surface == null)
                {
                    return;
                }

                try
                {
                    SDL_SetWindowIcon(window, surface);
                }
                finally
                {
                    SDL_DestroySurface(surface);
                }
            }
        }

        public void ShowMessageBox(string title, string message, SDL_MessageBoxFlags flags)
        {
            SDL_ShowSimpleMessageBox(flags, title, message, window);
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

        private void InitializeSdl()
        {
            SDL_SetHint("SDL_TOUCH_MOUSE_EVENTS", "0");
            SDL_SetHint("SDL_MOUSE_TOUCH_EVENTS", "0");
            if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_GAMEPAD))
            {
                throw new InvalidOperationException("SDL initialization failed: " + SDL_GetError());
            }

            sdlInitCalled = true;
        }

        private void ShowInitializedWindow()
        {
            if (window == null || windowShown)
            {
                return;
            }

            RefreshDrawableSize();
            SDL_ShowWindow(window);
            SDL_RaiseWindow(window);
            windowShown = true;
        }

        private void SetWindowTitle()
        {
            if (window != null)
            {
                SDL_SetWindowTitle(window, $"{Options.Title} - {GraphicsBackendName}");
            }
        }

        private void PumpEvents()
        {
            SDL_Event e;
            while (SDL_PollEvent(&e))
            {
                SDL_EventType type = (SDL_EventType)e.type;
                switch (type)
                {
                    case SDL_EVENT_QUIT:
                    case SDL_EVENT_WINDOW_CLOSE_REQUESTED:
                        RequestExit();
                        break;
                    case SDL_EVENT_WINDOW_RESIZED:
                    case SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED:
                    case SDL_EVENT_WINDOW_DISPLAY_CHANGED:
                    case SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED:
                        runtime?.Presentation.DisplayChanged();
                        RefreshDrawableSize();
                        break;
                    case SDL_EVENT_WINDOW_MINIMIZED:
                    case SDL_EVENT_WINDOW_HIDDEN:
                        windowMinimized = true;
                        break;
                    case SDL_EVENT_WINDOW_MAXIMIZED:
                    case SDL_EVENT_WINDOW_RESTORED:
                    case SDL_EVENT_WINDOW_SHOWN:
                    case SDL_EVENT_WINDOW_EXPOSED:
                        windowMinimized = false;
                        RefreshDrawableSize();
                        break;
                    case SDL_EVENT_WINDOW_FOCUS_GAINED:
                        inputSource.GravityInput?.Start();
                        IsActive = true;
                        TextInputHandler.OnWindowFocusGained();
                        frames.Reset();
                        break;
                    case SDL_EVENT_WINDOW_FOCUS_LOST:
                        inputSource.GravityInput?.Stop();
                        IsActive = false;
                        ReleaseMouseCapture();
                        inputSource.OnWindowFocusLost();
                        TextInputHandler.OnWindowFocusLost();
                        break;
                    case SDL_EVENT_WINDOW_MOUSE_LEAVE:
                        if (!mouseCaptured)
                        {
                            inputSource.OnWindowLeave();
                        }

                        break;
                    case SDL_EVENT_KEY_DOWN:
                        if (!e.key.repeat && !TextInputHandler.IsComposing)
                        {
                            inputSource.OnKeyDown(e.key);
                        }

                        break;
                    case SDL_EVENT_KEY_UP:
                        inputSource.OnKeyUp(e.key);
                        break;
                    case SDL_EVENT_MOUSE_MOTION:
                        if (e.motion.which != SDL_TOUCH_MOUSEID)
                        {
                            inputSource.OnMouseMotion(e.motion);
                        }

                        break;
                    case SDL_EVENT_MOUSE_BUTTON_DOWN:
                    case SDL_EVENT_MOUSE_BUTTON_UP:
                        if (e.button.which == SDL_TOUCH_MOUSEID)
                        {
                            break;
                        }

                        inputSource.OnMouseButton(e.button);
                        if (!inputSource.GetMouseState().AnyButtonPressed)
                        {
                            ReleaseMouseCapture();
                        }
                        else if (!mouseCaptured)
                        {
                            mouseCaptured = SDL_CaptureMouse(true);
                        }

                        break;
                    case SDL_EVENT_MOUSE_WHEEL:
                        if (e.wheel.which != SDL_TOUCH_MOUSEID)
                        {
                            inputSource.OnMouseWheel(e.wheel);
                        }

                        break;
                    case SDL_EVENT_FINGER_DOWN:
                    case SDL_EVENT_FINGER_MOTION:
                    case SDL_EVENT_FINGER_UP:
                    case SDL_EVENT_FINGER_CANCELED:
                        if (e.tfinger.touchID == SDL_MOUSE_TOUCHID)
                        {
                            break;
                        }

                        inputSource.OnTouchFinger(e.tfinger, type);
                        if (!inputSource.GetMouseState().AnyButtonPressed)
                        {
                            ReleaseMouseCapture();
                        }

                        break;
                    case SDL_EVENT_GAMEPAD_BUTTON_DOWN:
                        inputSource.SelectController((int)e.gbutton.which);
                        break;
                    case SDL_EVENT_GAMEPAD_ADDED:
                    case SDL_EVENT_GAMEPAD_REMOVED:
                        inputSource.OnControllerDevice(e.gdevice, type);
                        break;
                    case SDL_EVENT_SENSOR_UPDATE:
                        inputSource.GravityInput?.Handle(e.sensor);
                        break;
                    case SDL_EVENT_TEXT_INPUT:
                        runtime.Input.FlushPendingEvents();
                        TextInputHandler.OnTextInput(Marshal.PtrToStringUTF8((nint)e.text.text));
                        break;
                    case SDL_EVENT_TEXT_EDITING:
                        runtime.Input.FlushPendingEvents();
                        TextInputHandler.OnTextComposition(Marshal.PtrToStringUTF8((nint)e.edit.text) ?? "", e.edit.start, e.edit.length);
                        break;
                }
            }
        }

        private void UpdateAndDraw()
        {
            ApplyPendingDrawableSizeReset();
            TimeSpan elapsed = frames.Sample();
            runtime.SetActive(IsActive && !windowMinimized);
            bool drawn = runtime.TickAfterPump(elapsed);
            if (runtime.IsDisposed)
            {
                return;
            }

            UpdateAccessibility();
            if (!windowMinimized && (drawn || (!runtime.Presentation.Enabled && !runtime.ExitRequested)))
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                graphicsDriver.Present();
                runtime.Presentation.Submitted(start);
            }
            else
            {
                graphicsDriver.Submit();
            }
        }

        private void UpdateAccessibility()
        {
            bool visible = windowShown && !windowMinimized;
            bool focused = visible && IsActive;
            if (linuxAccessibility != null)
            {
                int x = 0, y = 0;
                SDL_GetWindowPosition(window, &x, &y);
                GetNativeVideoWindowSize(out int width, out int height);
                linuxAccessibility.Update(DrawableWidth, DrawableHeight, new Rect(x, y, width, height), visible, focused);
            }
            windowsAccessibility?.Update(DrawableWidth, DrawableHeight, visible, focused);
            if (macAccessibility != null)
            {
                GetNativeVideoWindowSize(out int width, out int height);
                macAccessibility.Update(DrawableWidth, DrawableHeight, width, height, visible, focused);
            }
        }

        private void RefreshDrawableSize()
        {
            if (window == null)
            {
                return;
            }

            int width, height;
            if (!SDL_GetWindowSizeInPixels(window, &width, &height))
            {
                return;
            }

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
            GetNativeVideoWindowSize(out logicalWidth, out logicalHeight);
            inputSource.SetWindowSize(logicalWidth, logicalHeight, DrawableWidth, DrawableHeight);
            TextInputHandler.SetWindowSize(logicalWidth, logicalHeight, DrawableWidth, DrawableHeight);
        }

        private void GetWindowScale(out double scaleX, out double scaleY)
        {
            int logicalWidth = 0;
            int logicalHeight = 0;
            if (window != null)
            {
                GetNativeVideoWindowSize(out logicalWidth, out logicalHeight);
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

        private double CurrentRefresh()
        {
            var mode = SDL_GetCurrentDisplayMode(SDL_GetDisplayForWindow(window));
            if (mode == null) return 0;
            return mode->refresh_rate_denominator > 0 && mode->refresh_rate_numerator > 0
                ? (double)mode->refresh_rate_numerator / mode->refresh_rate_denominator : mode->refresh_rate;
        }

        private (int Width, int Height) GetDisplaySize()
        {
            SDL_DisplayMode* mode = SDL_GetCurrentDisplayMode(SDL_GetDisplayForWindow(window));
            if (mode != null && mode->w > 0 && mode->h > 0)
            {
                return ((int)Math.Round(mode->w * mode->pixel_density), (int)Math.Round(mode->h * mode->pixel_density));
            }
            return (DrawableWidth, DrawableHeight);
        }

        private void ReleaseMouseCapture()
        {
            if (!mouseCaptured)
            {
                return;
            }

            mouseCaptured = false;
            SDL_CaptureMouse(false);
        }

        public void Dispose()
        {
            loop.VerifyAccess();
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
            cleanup.Run(() => graphicsDriver?.Dispose());
            graphicsDriver = null;
            cleanup.Run(() => inputSource.DisposeGameControllers());
            cleanup.Run(() => inputSource.GravityInput?.Stop());
            cleanup.Run(() => TextInputHandler?.Dispose());
            foreach (nint cursorHandle in cursorCache.Values)
            {
                cleanup.Run(() => SDL_DestroyCursor((SDL_Cursor*)cursorHandle));
            }

            cleanup.Run(() => cursorCache.Clear());
            foreach (nint cursorHandle in systemCursorCache.Values)
            {
                cleanup.Run(() => SDL_DestroyCursor((SDL_Cursor*)cursorHandle));
            }

            cleanup.Run(() => systemCursorCache.Clear());
            cleanup.Run(ReleaseMouseCapture);
            if (window != null)
            {
                cleanup.Run(() => SDL_DestroyWindow(window));
            }

            window = null;
            cleanup.Run(() => audio?.Dispose());
            if (sdlInitCalled)
            {
                cleanup.Run(SDL_Quit);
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
