using WindEngine.UI;

namespace WindEngine
{
    public sealed class InputDispatcher : IDisposable
    {
        private readonly IInputSource source;
        private readonly UiManager ui;
        private readonly UiServices services;
        private readonly AppLoop loop;
        private InputKeyboardState previousKeyboard = InputKeyboardState.Empty;
        private InputMouseState previousMouse;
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
        public event Action<InputGamePadFrame> GamepadsPolled;
        public event Action<InputEvent> EventReceived;
        public InputDispatcher(IInputSource source, UiManager ui, AppLoop loop = null)
        {
            this.source = source ?? throw new ArgumentNullException(nameof(source));
            this.ui = ui;
            this.services = ui.Services;
            this.loop = loop;
            Controller.SetInputSource(source);
            if (this.services.TextInput != null)
            {
                this.services.TextInput.TextInput += OnText;
                this.services.TextInput.TextComposition += OnComposition;
                if (this.services.TextInput is ITextInputEditHandler editor)
                {
                    editor.TextEdit += OnEdit;
                }
            }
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

            pollTimestamp = 0;
            Gestures.Advance(timeSeconds);

            InputGamePadFrame incoming = this.source.GetGamePads();
            Gamepads = InputGamePadFrame.AssignSlots(Gamepads, incoming);
            GamepadsPolled?.Invoke(Gamepads);
            InputGamePadState gamepad = incoming[0];
            for (int slot = 1; !gamepad.IsConnected && slot < InputGamePadFrame.Capacity; slot++)
                gamepad = incoming[slot];
            Controller.UpdateGamepadVibration(gamepad, this.services.Registry.GetBool("input.vibration") ?? true);
            this.ui.HandleGamepadState(gamepad, this.timeSeconds);
        }

        public void Dispatch(InputEvent input)
        {
            using AppLoop.Scope scope = loop?.Enter() ?? default;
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
                    int x = (int)this.services.ScreenScales.InvMapTouchX(mouse.Position.X);
                    int y = (int)this.services.ScreenScales.InvMapTouchY(mouse.Position.Y);
                    if (mouse.Position != this.previousMouse.Position)
                    {
                        this.ui.HandleMouseMove(x, y);
                    }

                    Button(mouse.LeftButton, this.previousMouse.LeftButton, 1);
                    Button(mouse.RightButton, this.previousMouse.RightButton, -1);
                    Button(mouse.MiddleButton, this.previousMouse.MiddleButton, 3);
                    int verticalDelta = unchecked(mouse.ScrollWheelValue - this.previousMouse.ScrollWheelValue);
                    int horizontalDelta = unchecked(mouse.HorizontalScrollWheelValue - this.previousMouse.HorizontalScrollWheelValue);
                    if (verticalDelta != 0 || horizontalDelta != 0)
                    {
                        this.ui.HandleMouseWheel(verticalDelta, horizontalDelta, x, y);
                    }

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
                            this.ui.HandleMouseDown(x, y, clicks);
                        }
                        else
                        {
                            this.ui.HandleMouseUp(x, y, clicks);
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
                    Touch touch = new()
                    {
                        IdEnt = state.Id,
                        Location = this.services.ScreenScales.InvMapTouch(new FPoint(state.Position.X, state.Position.Y)),
                        PreviousLocation = this.services.ScreenScales.InvMapTouch(new FPoint(state.PreviousPosition.X, state.PreviousPosition.Y)),
                        Timestamp = lastTouchTime,
                        TapCount = 1
                    };
                    Gestures.ContactChanged(state.Id, state.State, new((float)touch.Location.X, (float)touch.Location.Y), lastTouchTime);
                    if (state.State == InputTouchState.Pressed)
                    {
                        touch.Phase = TouchPhase.TouchBegan;
                        this.ui.HandleTouchBegan(touch);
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
            DisposalBatch cleanup = new();
            cleanup.Run(Reset);
            if (this.services.TextInput != null)
            {
                this.services.TextInput.TextInput -= OnText;
                this.services.TextInput.TextComposition -= OnComposition;
                if (this.services.TextInput is ITextInputEditHandler editor)
                {
                    editor.TextEdit -= OnEdit;
                }
            }

            cleanup.ThrowIfFailed("Input cleanup failed.");
        }
    }
}
