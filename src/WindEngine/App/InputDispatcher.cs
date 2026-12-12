using WindEngine.Display;
using WindEngine.UI.Core;

namespace WindEngine.App
{
    public sealed class InputDispatcher : IDisposable
    {
        private readonly IInputSource source;
        private readonly UiManager ui;
        private readonly UiServices services;
        private readonly AppLoop loop;
        private bool disposed;
        private InputKeyboardState previousKeyboard = InputKeyboardState.Empty;
        private InputMouseState previousMouse;
        private Viewport mouseViewport;
        private double timeSeconds;
        private double lastTouchTime;
        private long pollTimestamp;
        public TouchGestures Gestures { get; } = new();
        public InputController Controller { get; } = new();

        /// <summary>Standard gravity in meters per second squared.</summary>
        public const float StandardGravity = 9.80665f;

        /// <inheritdoc cref="IInputSource.GetGravity"/>
        public System.Numerics.Vector3? Gravity => source.GetGravity();

        private readonly Dictionary<int, InputTouch> activeTouches = new();
        /// <summary>Current host mouse state, in drawable coordinates.</summary>
        public InputMouseState Mouse => previousMouse;
        /// <summary>Currently pressed contacts in drawable coordinates. Updated as input events are dispatched.</summary>
        public IReadOnlyCollection<InputTouch> Touches => activeTouches.Values;
        public InputGamePadFrame Gamepads { get; private set; }
        private readonly int?[] vibratingPlayers = new int?[InputGamePadFrame.Capacity];

        public InputGamePadState GetGamepad(int player, StickDeadZone left = default, StickDeadZone right = default)
        {
            var pad = Gamepads[player];
            return pad with { LeftStick = left.Apply(pad.LeftStick), RightStick = right.Apply(pad.RightStick) };
        }

        public GamepadCapabilities GetGamepadCapabilities(int player)
        {
            var pad = Gamepads[player];
            return pad.IsConnected ? source.GetGamepadCapabilities(pad) : default;
        }

        /// <summary>Replace this player's effect. Motor strengths range from zero to one, with a maximum duration of five seconds.</summary>
        public bool SetGamepadVibration(int player, float leftMotor, float rightMotor, TimeSpan duration)
        {
            if (!float.IsFinite(leftMotor) || leftMotor < 0 || leftMotor > 1) throw new ArgumentOutOfRangeException(nameof(leftMotor));
            if (!float.IsFinite(rightMotor) || rightMotor < 0 || rightMotor > 1) throw new ArgumentOutOfRangeException(nameof(rightMotor));
            var pad = Gamepads[player];
            if (!pad.IsConnected || pad.IsKeyboard) return false;
            bool stop = duration <= TimeSpan.Zero || (leftMotor == 0 && rightMotor == 0);
            if (!stop && services.Registry.GetBool("input.vibration") == false) return false;
            duration = stop ? TimeSpan.Zero : TimeSpan.FromMilliseconds(Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 1, 5000));
            if (!source.SetGamepadVibration(pad.DeviceId, stop ? 0 : leftMotor, stop ? 0 : rightMotor, duration)) return false;
            Controller.ForgetReplacedVibration(pad.DeviceId);
            vibratingPlayers[player] = stop ? null : pad.DeviceId;
            return true;
        }

        private void StopInactiveGamepads(bool enabled)
        {
            for (int i = 0; i < vibratingPlayers.Length; i++)
            {
                if (vibratingPlayers[i] is not int id || (enabled && Gamepads[i].IsConnected && Gamepads[i].DeviceId == id)) continue;
                vibratingPlayers[i] = null;
                source.SetGamepadVibration(id, 0, 0, TimeSpan.Zero);
            }
        }

        public event Action<InputGamePadFrame> GamepadsPolled;
        public event Action<InputEvent> EventReceived;
        public InputDispatcher(IInputSource source, UiManager ui, AppLoop loop = null)
        {
            this.source = source ?? throw new ArgumentNullException(nameof(source));
            this.ui = ui;
            this.services = ui.Services;
            this.loop = loop;
            Controller.SetInputSource(source);
            if (services.TextInput == null) return;
            try
            {
                services.TextInput.TextInput += OnText;
                services.TextInput.TextComposition += OnComposition;
                if (services.TextInput is ITextInputEditHandler editor) editor.TextEdit += OnEdit;
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        // Ordered host queues can span multiple resizes between two polls. Keep only the
        // boundaries needed by pending samples. Polled states use the current viewport.
        private readonly List<(long End, Viewport Viewport)> previousViewports = new();

        internal void BeforeViewportChange(Viewport previous)
        {
            if (source.SupportsOrderedInput)
                previousViewports.Add((System.Diagnostics.Stopwatch.GetTimestamp(), previous));
        }

        private Viewport ViewportAt(long timestamp)
        {
            if (timestamp != 0)
                foreach (var entry in previousViewports)
                    if (timestamp < entry.End) return entry.Viewport;
            return services.Viewport;
        }

        public void Poll(TimeSpan elapsed)
        {
            using AppLoop.Scope scope = loop?.Enter() ?? default;
            this.timeSeconds += Math.Max(0, elapsed.TotalSeconds);
            pollTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
            if (this.source.SupportsOrderedInput)
            {
                while (this.source.TryDequeueInputEvent(out InputEvent input))
                {
                    Dispatch(input);
                }
            }
            else
            {
                bool queuedMouse = false;
                while (this.source.TryDequeueMouseState(out InputMouseState mouse))
                {
                    Dispatch(InputEvent.Mouse(mouse));
                    queuedMouse = true;
                }

                if (!queuedMouse)
                {
                    Dispatch(InputEvent.Mouse(this.source.GetMouseState()));
                }

                Dispatch(InputEvent.Keyboard(this.source.GetKeyboardState()));
                foreach (InputTouch touch in this.source.GetTouchState())
                {
                    Dispatch(InputEvent.Touch(touch));
                }
            }

            previousViewports.Clear();
            pollTimestamp = 0;
            Gestures.Advance(timeSeconds);

            InputGamePadFrame incoming = this.source.GetGamePads();
            Gamepads = InputGamePadFrame.AssignSlots(Gamepads, incoming);
            bool vibrationEnabled = this.services.Registry.GetBool("input.vibration") ?? true;
            StopInactiveGamepads(vibrationEnabled);
            GamepadsPolled?.Invoke(Gamepads);
            InputGamePadState gamepad = incoming[0];
            for (int slot = 1; !gamepad.IsConnected && slot < InputGamePadFrame.Capacity; slot++)
                gamepad = incoming[slot];
            Controller.UpdateGamepadVibration(gamepad, vibrationEnabled);
            this.ui.HandleGamepadState(gamepad, this.timeSeconds);
        }

        public void Dispatch(InputEvent input)
        {
            using AppLoop.Scope scope = loop?.Enter() ?? default;
            if (input.Kind is InputEventKind.Mouse or InputEventKind.Touch && input.Viewport == null)
                input = input.Project(ViewportAt(input.EnqueueTimestamp));
            switch (input.Kind)
            {
                case InputEventKind.Keyboard:
                    InputKeyboardState keyboard = input.KeyboardState;
                    Array.Clear(this.services.KeyDown);
                    foreach (KeyCode key in keyboard.PressedKeys)
                    {
                        if ((uint)key < this.services.KeyDown.Length)
                        {
                            this.services.KeyDown[(int)key] = true;
                        }
                    }

                    foreach (KeyCode key in this.previousKeyboard.PressedKeys)
                    {
                        if (keyboard.IsKeyUp(key))
                        {
                            this.ui.HandleKeyUp(key);
                        }
                    }

                    foreach (KeyCode key in keyboard.PressedKeys)
                    {
                        if (this.previousKeyboard.IsKeyUp(key))
                        {
                            this.ui.HandleKeyDown(key);
                        }
                    }

                    this.previousKeyboard = keyboard;
                    break;
                case InputEventKind.Mouse:
                    InputMouseState mouse = input.MouseState;
                    float x = input.LogicalPosition.X, y = input.LogicalPosition.Y;
                    if (mouse.Position != this.previousMouse.Position || input.Viewport != mouseViewport)
                    {
                        this.ui.HandleMouseMove(x, y, input.IsInsideViewport);
                    }

                    Button(mouse.LeftButton, this.previousMouse.LeftButton, 1);
                    Button(mouse.RightButton, this.previousMouse.RightButton, -1);
                    Button(mouse.MiddleButton, this.previousMouse.MiddleButton, 3);
                    int verticalDelta = unchecked(mouse.ScrollWheelValue - this.previousMouse.ScrollWheelValue);
                    int horizontalDelta = unchecked(mouse.HorizontalScrollWheelValue - this.previousMouse.HorizontalScrollWheelValue);
                    if (verticalDelta != 0 || horizontalDelta != 0)
                    {
                        this.ui.HandleMouseWheel(verticalDelta, horizontalDelta, x, y, input.IsInsideViewport);
                    }

                    mouseViewport = input.Viewport;
                    this.previousMouse = mouse;
                    break;
                    void Button(InputButtonState current, InputButtonState previous, int clicks)
                    {
                        if (current == previous)
                        {
                            return;
                        }

                        if (current == InputButtonState.Pressed)
                        {
                            this.ui.HandleMouseDown(x, y, clicks, input.IsInsideViewport);
                        }
                        else
                        {
                            this.ui.HandleMouseUp(x, y, clicks, input.IsInsideViewport);
                        }
                    }

                case InputEventKind.Touch:
                    InputTouch state = input.TouchState;
                    switch (state.State)
                    {
                        case InputTouchState.Pressed:
                            activeTouches[state.Id] = state;
                            break;
                        case InputTouchState.Moved:
                            if (activeTouches.ContainsKey(state.Id)) activeTouches[state.Id] = state;
                            break;
                        case InputTouchState.CanceledAll:
                            activeTouches.Clear();
                            break;
                        default:
                            activeTouches.Remove(state.Id);
                            break;
                    }
                    double sampleTime = timeSeconds;
                    if (pollTimestamp != 0 && input.EnqueueTimestamp != 0 && input.EnqueueTimestamp < pollTimestamp)
                        sampleTime -= System.Diagnostics.Stopwatch.GetElapsedTime(input.EnqueueTimestamp, pollTimestamp).TotalSeconds;
                    lastTouchTime = Math.Clamp(sampleTime, lastTouchTime, timeSeconds);
                    var previous = input.Viewport.Transform.PixelsToLogical(state.PreviousPosition.X, state.PreviousPosition.Y);
                    Touch touch = new()
                    {
                        IdEnt = state.Id,
                        Location = new(input.LogicalPosition.X, input.LogicalPosition.Y),
                        PreviousLocation = new(previous.X, previous.Y),
                        Timestamp = lastTouchTime,
                        TapCount = 1
                    };
                    Gestures.ContactChanged(state.Id, state.State, new((float)touch.Location.X, (float)touch.Location.Y), lastTouchTime);
                    if (state.State == InputTouchState.Pressed)
                    {
                        touch.Phase = TouchPhase.TouchBegan;
                        this.ui.HandleTouchBegan(touch, input.IsInsideViewport);
                    }
                    else if (state.State == InputTouchState.Moved)
                    {
                        touch.Phase = TouchPhase.TouchMoved;
                        this.ui.HandleTouchMoved(touch);
                    }
                    else if (state.State == InputTouchState.Released)
                    {
                        touch.Phase = TouchPhase.TouchEnded;
                        this.ui.HandleTouchEnded(touch);
                    }
                    else if (state.State == InputTouchState.Invalid)
                    {
                        this.ui.HandleTouchCanceled(touch);
                    }
                    else if (state.State == InputTouchState.CanceledAll)
                    {
                        this.ui.HandleTouchesCanceled();
                    }

                    break;
                case InputEventKind.Reset:
                    Reset();
                    this.previousMouse = this.previousMouse with
                    {
                        ScrollWheelValue = input.MouseState.ScrollWheelValue,
                        HorizontalScrollWheelValue = input.MouseState.HorizontalScrollWheelValue
                    };
                    break;
                case InputEventKind.CancelMouse:
                    this.previousMouse = this.previousMouse with { Position = new(-1, -1), LeftButton = InputButtonState.Released, RightButton = InputButtonState.Released, MiddleButton = InputButtonState.Released, XButton1 = default, XButton2 = default };
                    this.ui.CancelMouseInput();
                    break;
            }

            EventReceived?.Invoke(input);
        }

        private void OnText(object sender, TextInputReceivedEventArgs args)
        {
            using AppLoop.Scope scope = loop?.Enter() ?? default;
            this.ui.GetFocusedTextInput()?.CommitTextInput(args.Text);
        }

        private void OnComposition(object sender, TextCompositionEventArgs args)
        {
            using AppLoop.Scope scope = loop?.Enter() ?? default;
            this.ui.GetFocusedTextInput()?.ApplyTextComposition(args);
        }

        private void OnEdit(object sender, TextInputEditEventArgs args)
        {
            using AppLoop.Scope scope = loop?.Enter() ?? default;
            args.AcceptedState = this.ui.GetFocusedTextInput()?.ApplyTextInputEdit(args.Edit) ?? TextInputState.CreateEmpty();
        }
        public void Reset()
        {
            using AppLoop.Scope scope = loop?.Enter() ?? default;
            StopInactiveGamepads(false);
            Gamepads = default;
            Gestures.Reset();
            activeTouches.Clear();
            this.previousKeyboard = InputKeyboardState.Empty;
            this.previousMouse = new InputMouseState(new(-1, -1), default, default, this.previousMouse.ScrollWheelValue)
            {
                HorizontalScrollWheelValue = this.previousMouse.HorizontalScrollWheelValue
            };
            Array.Clear(this.services.KeyDown);
            this.ui.CancelInput();
            Controller.StopGamepadVibration();
        }

        public void Dispose()
        {
            loop?.VerifyAccess();
            if (disposed) return;
            disposed = true;
            DisposalBatch cleanup = new();
            cleanup.Run(Reset);
            if (services.TextInput is { } text)
            {
                cleanup.Run(() => text.TextInput -= OnText);
                cleanup.Run(() => text.TextComposition -= OnComposition);
                if (text is ITextInputEditHandler editor) cleanup.Run(() => editor.TextEdit -= OnEdit);
            }

            cleanup.ThrowIfFailed("Input cleanup failed.");
        }
    }
}
