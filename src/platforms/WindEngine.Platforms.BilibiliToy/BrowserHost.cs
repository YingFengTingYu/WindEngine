using WindEngine.Input;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.App.Services;
using WindEngine.Audio.Decoding;
using WindEngine.Platforms.BilibiliToy.Audio;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.BilibiliToy
{
    public sealed class BrowserHost : IBrowserSession, IGraphicsDriverHost, IDisposable
    {
        private readonly IBrowserBridge bridge;
        private readonly BrowserInteraction interaction;
        private readonly BrowserGraphicsBackend backend;
        private readonly BrowserInputSource input;
        private readonly BrowserTextInputHandler textInput;
        private readonly BrowserAudioEngine audio;
        private readonly BrowserAccessibility accessibility;
        private readonly AppLoop loop = new() { SupportsSynchronousCrossThreadDispatch = false };
        private bool disposed;
        private readonly Dictionary<int, TaskCompletionSource> cacheRequests = [];
        private int cacheRequest;

        private Task RestoreCacheFolderAsync(string name)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            int id = ++cacheRequest;
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            cacheRequests.Add(id, ready);
            try { bridge.RestoreCacheFolder(name, id); }
            catch { cacheRequests.Remove(id); throw; }
            return ready.Task;
        }

        public void CompleteCacheFolder(int id, string error)
        {
            if (!cacheRequests.Remove(id, out var ready)) return;
            if (string.IsNullOrEmpty(error)) ready.SetResult();
            else ready.SetException(new IOException(error));
        }
        public void ActivateNotification(string payload) => Application.Notifications.ReceiveActivation(payload);
        public Application Application { get; private set; }
        public BrowserHostOptions Options { get; }
        public nint WindowHandle => 0;
        public int BackBufferWidth { get; private set; }
        public int BackBufferHeight { get; private set; }
        public int DisplayWidth => BackBufferWidth;
        public int DisplayHeight => BackBufferHeight;
        public bool CanToggleFullScreen => this.bridge.CanToggleFullScreen();
        public bool IsFullScreen { get; private set; }
        public bool IsRenderThread => this.loop.CheckAccess();

        public BrowserHost(IBrowserBridge bridge, Func<AppHostServices, Application> createApp, BrowserHostOptions? options = null, BrowserGraphicsDrivers? drivers = null, IRegistry? registry = null, MusicDecoderRegistry? musicDecoders = null)
        {
            this.bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            this.loop.SetWakeCallback(bridge.RequestLoopPump);
            interaction = new BrowserInteraction(bridge, loop);
            Options = options ?? new();
            if (Options.Width < 1 || Options.Height < 1 || Options.LogicalWidth < 1 || Options.LogicalHeight < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options));
            }

            BackBufferWidth = Options.Width;
            BackBufferHeight = Options.Height;
            this.input = new(bridge.SetGamepadMotors, bridge.GetGamepadControls);
            this.textInput = new(SetTextInputEnabled, bridge.SetClipboardText, interaction.WriteClipboardAsync, interaction.ReadClipboardAsync);
            try
            {
                this.backend = (drivers ?? BrowserGraphicsDrivers.CreateDefault()).Create(this, bridge, Options.GraphicsBackend);
                if (Options.EnableAudio)
                {
                    this.audio = new(bridge);
                }

                string cache = bridge.GetCacheDirectory();
                var storage = new GameStorage(new KeyValueUserData(bridge.ReadSetting, bridge.WriteSetting), string.IsNullOrEmpty(cache) ? null : cache, null) { RestoreCacheFolderAsync = RestoreCacheFolderAsync };
                Application = AppHostServices.Create(createApp, new(this.backend.Driver, this.input, registry ?? new BrowserRegistry(bridge), SetCursor)
                {
                    TextInput = this.textInput,
                    Audio = this.audio,
                    MusicDecoders = musicDecoders,
                    Loop = this.loop,
                    Presentation = PresentationHost.System("Browser compositor owns presentation.", 60, beginDraw: this.backend.Begin),
                    Notifications = bridge.SupportsNotifications()
                        ? new SystemNotifications(NotificationDelivery.WhileRunning, async () => await bridge.RequestNotifications() != 0,
                            items => Task.FromResult(bridge.ReplaceNotifications(NotificationJson.Serialize(items))))
                        : new(),
                    OpenMicrophoneAsync = () => BrowserMicrophone.OpenAsync(bridge),
                    SystemLanguageProvider = Options.SystemLanguageProvider,
                    Speech = BrowserAccessibilityOutput.Platform(bridge),
                    Storage = storage,
                    Interaction = interaction.Create(),
                    OpenResourceFile = path => new BrowserAssetStream(bridge, path),
                    SupportsBackgroundPreparation = false,
                    TextureCache = new BrowserTextureConversionCache(storage.CacheDirectory)
                });
                Application.Resize(BackBufferWidth, BackBufferHeight, Options.LogicalWidth, Options.LogicalHeight);
                Application.Initialize();
                accessibility = new(Application, bridge);
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        public void CompleteInteraction(int id, int status, string text, byte[] data) =>
            interaction.Complete(id, status, text, data);

        public bool Frame(double elapsedSeconds)
        {
            if (this.disposed || Application.ExitRequested)
            {
                return false;
            }

            if (!double.IsFinite(elapsedSeconds) || elapsedSeconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
            }

            bool drawn = Application.Tick(TimeSpan.FromSeconds(elapsedSeconds));
            if (Application.IsDisposed) return false;
            accessibility.Update(BackBufferWidth, BackBufferHeight, Application.IsActive);
            if (drawn)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                this.backend.Present();
                Application.Presentation.Submitted(start);
            }

            return !Application.ExitRequested;
        }

        public bool PerformAccessibilityAction(int id, string action, double value, string text) =>
            !disposed && accessibility.Perform(id, action, value, text);

        public void SetActive(bool active)
        {
            if (this.disposed)
            {
                return;
            }

            if (Application.IsActive == active) return;
            Application.SetActive(active);
            if (!active)
            {
                this.input.Gravity = null;
                this.input.ResetInput();
                this.audio?.Flush();
                Application.Registry.Flush();
            }
        }

        public void UpdateTextInputOcclusion(int height) =>
            textInput.VirtualKeyboardHeight = textInput.Enabled ? Math.Clamp(height, 0, BackBufferHeight) : 0;

        // Browser focus must be requested inside the user gesture, before queued input runs next frame.
        public bool HitTestFocusedTextInput(double x, double y)
        {
            if (disposed || !textInput.Enabled) return false;
            var viewport = Application.Viewport;
            if (!viewport.ContentPixels.Contains((float)x, (float)y)) return false;
            var point = System.Numerics.Vector2.Transform(viewport.Transform.PixelsToLogical((float)x, (float)y), Application.Input.PointerTransform);
            return Application.UI.HitTestFocusedTextInput(point.X, point.Y);
        }

        public void UpdateSurfaceSize(int width, int height) => UpdateSurfaceMetrics(width, height, 0, 0, 0, 0);

        public void UpdateSurfaceMetrics(int width, int height, float left, float top, float right, float bottom)
        {
            if (this.disposed || width < 1 || height < 1 || width > 16384 || height > 16384)
            {
                return;
            }

            UI.Geometry.UiThickness safeArea = new(left, top, right, bottom);
            if (width == BackBufferWidth && height == BackBufferHeight)
            {
                Application.SetSafeAreaInsets(safeArea);
                return;
            }

            BackBufferWidth = width;
            BackBufferHeight = height;
            this.backend.Resize(width, height);
            Application.Resize(width, height, Options.LogicalWidth, Options.LogicalHeight, safeArea);
            Application.Cursor.Refresh();
        }

        public void UpdateFullScreenState(bool fullScreen)
        {
            IsFullScreen = fullScreen;
            this.backend.SetFullScreenState(fullScreen);
        }

        public void PumpLoop()
        {
            if (!this.disposed)
            {
                this.loop.Pump();
            }
        }

        public void InvokeOnRenderThread(Action action) => this.loop.Invoke(action);
        public T InvokeOnRenderThread<T>(Func<T> action) => this.loop.Invoke(action);
        public void SetPreferredWindowSize(int width, int height)
        {
        }

        public void SetFullScreen(bool fullScreen) => this.bridge.SetWebGLFullScreen(fullScreen);
        public void ToggleFullScreen() => SetFullScreen(!IsFullScreen);
        private void SetCursor(CursorRequest request)
        {
            string fallback = request.Type switch
            {
                MouseCursorType.Link => "pointer",
                MouseCursorType.Text => "text",
                _ => "default"
            };
            string css = request.Png.IsEmpty ? fallback : $"url(data:image/png;base64,{Convert.ToBase64String(request.Png.Span)}) {request.HotSpotX} {request.HotSpotY}, {fallback}";
            this.bridge.SetWebGLCursor(css);
        }

        public void UpdatePointerInput(double x, double y, bool leftDown, bool rightDown, int wheelDelta)
        {
            UpdateMouseInput(x, y, leftDown, rightDown, false, wheelDelta, 0);
        }

        public void UpdateMouseInput(double x, double y, bool leftDown, bool rightDown, bool middleDown, int wheelDelta, int horizontalDelta)
        {
            UpdateMouseButtons(x, y, (leftDown ? 1 : 0) | (rightDown ? 2 : 0) | (middleDown ? 4 : 0), wheelDelta, horizontalDelta);
        }

        public void UpdateMouseButtons(double x, double y, int buttons, int wheelDelta, int horizontalDelta)
        {
            input.UpdateMouse(new((float)x, (float)y), buttons, wheelDelta, horizontalDelta);
        }

        public void UpdateTouchInput(int pointerId, double x, double y, int phase)
        {
            InputTouchState state = phase switch
            {
                0 => InputTouchState.Pressed,
                1 => InputTouchState.Moved,
                2 => InputTouchState.Released,
                _ => InputTouchState.Invalid
            };
            if (phase is >= 0 and <= 3)
            {
                this.input.UpdateTouch(pointerId, Clamp(x, BackBufferWidth), Clamp(y, BackBufferHeight), state);
            }
        }

        public void UpdateKeyboardInput(int keyCode, bool pressed)
        {
            if (keyCode > 0 && keyCode < 255)
            {
                this.input.SetKey((KeyCode)keyCode, pressed);
            }
        }

        public void UpdateGravity(float x, float y, float z)
        {
            if (!disposed && Options.EnableGravity && Application.IsActive)
            {
                input.Gravity = float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z) ? new(x, y, z) : null;
            }
        }

        public void UpdateGamepadSlot(int slot, int deviceId, int buttons, float leftX, float leftY, float leftTrigger, float rightTrigger, float rightX, float rightY, int type) => this.input.SetGamepadSlot(slot, Gamepad(deviceId, buttons, leftX, leftY, leftTrigger, rightTrigger, rightX, rightY, type));
        private static InputGamePadState Gamepad(int deviceId, int buttons, float leftX, float leftY, float leftTrigger, float rightTrigger, float rightX, float rightY, int type) => deviceId < 0 ? default : new(deviceId, (InputGamePadButtons)buttons, new(leftX, leftY), leftTrigger, rightTrigger, new(rightX, rightY))
        {
            Type = (InputGamePadType)type
        };
        public void ResetInput() => this.input.ResetInput();
        public void ClearPointerInput() => this.input.ClearPointerState();
        public void ClearKeyboardInput() => this.input.ClearKeys();
        private void SetTextInputEnabled(bool enabled, TextInputState state)
        {
            static int Hint(bool? value) => value == null ? -1 : value.Value ? 1 : 0;
            var options = state.Options;
            string mode = options.KeyboardType switch
            {
                TextKeyboardType.Number => "numeric",
                TextKeyboardType.Decimal => "decimal",
                TextKeyboardType.Phone => "tel",
                TextKeyboardType.Email => "email",
                TextKeyboardType.Url => "url",
                _ => "text"
            };
            string action = options.ReturnKeyType switch
            {
                TextReturnKeyType.Return => "enter",
                TextReturnKeyType.Go => "go",
                TextReturnKeyType.Search => "search",
                TextReturnKeyType.Send => "send",
                TextReturnKeyType.Next => "next",
                TextReturnKeyType.Done => "done",
                _ => state.Multiline && !options.SubmitOnEnter ? "enter" : "done"
            };
            var caret = state.CaretRectangle;
            bridge.SetTextInputEnabled(enabled, enabled ? state.Text : string.Empty, state.SelectionAnchor, state.SelectionCaret,
                state.MaxLength, caret.X, caret.Y, caret.Width, caret.Height, state.Multiline, state.IsSecure, mode, action,
                Hint(options.AutoCorrect), Hint(options.AutoCapitalize), Hint(options.Suggestions), options.SubmitOnEnter);
        }

        public void DispatchTextInputShortcut(int keyCode)
        {
            if (keyCode > 0 && keyCode < 255)
            {
                this.input.PulseTextInputShortcut((KeyCode)keyCode);
            }
        }

        public void DispatchTextInput(string text)
        {
            if (FlushEditorInput()) this.textInput.OnTextInput(text);
        }

        public void DispatchClipboardPaste(string text, string expectedText, int anchor, int caret, bool editing)
        {
            var target = editing ? Application.UI.GetFocusedTextInput() : null;
            int revision = this.textInput.EditingRevision;
            this.input.QueueInputAction(() =>
            {
                if (revision != this.textInput.EditingRevision) return;
                if (!editing)
                {
                    if (!this.textInput.Enabled && Application.UI.GetFocusedTextInput() == null)
                    {
                        this.textInput.UpdateClipboardText(text);
                        this.input.PulseTextInputShortcut((KeyCode)'V', Application.Input.Dispatch);
                    }
                    return;
                }

                if (!this.textInput.Enabled || target == null || target != Application.UI.GetFocusedTextInput() || target.IsComposing ||
                    target.Text != expectedText || target.SelectionStart != anchor || target.CursorIndex != caret) return;

                this.textInput.UpdateClipboardText(text);
                target.InsertText(text);
            });
        }

        public BrowserTextState DispatchTextEdit(int start, int end, string text, int anchor, int caret) =>
            DispatchNativeTextInput(TextInputEdit.ReplaceRange(start, end, text, anchor, caret));
        public BrowserTextState DispatchTextSelection(int anchor, int caret) => DispatchNativeTextInput(TextInputEdit.SetSelection(anchor, caret));

        // A queued click can switch editors. Never apply the old editor's native edit to its successor.
        private bool FlushEditorInput()
        {
            if (!this.textInput.Enabled || !Application.IsActive) return false;
            int revision = this.textInput.EditingRevision;
            Application.Input.FlushPendingEvents();
            return revision == this.textInput.EditingRevision && !Application.IsDisposed && Application.IsActive;
        }

        private BrowserTextState DispatchNativeTextInput(TextInputEdit edit) =>
            ToBrowserState(FlushEditorInput() ? this.textInput.DispatchTextEdit(edit) : this.textInput.State);

        public void DispatchTextComposition(string text, int start, int length)
        {
            if (FlushEditorInput()) this.textInput.DispatchTextComposition(text, start, length);
        }

        public void DispatchTextCompositionRange(string text, int start, int length, int replacementStart, int replacementEnd)
        {
            if (FlushEditorInput()) this.textInput.DispatchTextComposition(text, start, length, (replacementStart, replacementEnd));
        }

        public void UpdateClipboardText(string text) => this.textInput.UpdateClipboardText(text);
        private static BrowserTextState ToBrowserState(TextInputState state) => new(state.Text, state.SelectionAnchor, state.SelectionCaret, state.MaxLength, state.Multiline);
        private static int Clamp(double value, int length) => double.IsFinite(value) ? (int)Math.Clamp(Math.Round(value), 0, Math.Max(0, length - 1)) : 0;
        public void Dispose()
        {
            loop.VerifyAccess();
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            foreach (var ready in cacheRequests.Values) ready.TrySetCanceled();
            cacheRequests.Clear();
            DisposalBatch cleanup = new();
            cleanup.Dispose(accessibility);
            cleanup.Run(() => this.textInput?.StopTextInput());
            if (Application != null)
            {
                cleanup.Run(() => Application.Dispose());
            }
            else
            {
                cleanup.Run(() => this.backend?.Driver.Dispose());
            }

            cleanup.Run(() => this.audio?.Dispose());
            cleanup.Run(interaction.Close);
            cleanup.Dispose(this.loop);
            cleanup.ThrowIfFailed("Platform host cleanup failed.");
        }
    }
}
