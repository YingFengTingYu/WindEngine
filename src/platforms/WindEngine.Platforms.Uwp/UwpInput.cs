using WindEngine;
using System.Runtime.CompilerServices;
using System.Text;
using Windows.Devices.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Gaming.Input;
using Windows.UI.Core;
using Windows.UI.Input;
using Windows.Graphics.Display;

namespace WindEngine.Platforms.Uwp
{
    internal sealed class UwpInput : IInputSource, ITextInputHandler, IAsyncClipboardReader, IAsyncClipboardHandler, IDisposable
    {
        private readonly Func<double> scale;
        private readonly CoreWindow window;
        private readonly HashSet<KeyCode> keys = [];
        private readonly Queue<InputEvent> events = new();
        private readonly Dictionary<int, InputPoint> touches = [];
        private readonly List<InputTouch> stationaryTouches = [];
        private readonly ConditionalWeakTable<Gamepad, GamepadId> gamepadIds = new();
        private InputMouseState mouse = new(new InputPoint(-1, -1), default, default, 0);
        private bool mouseCaptured;
        private int nextGamepadId;
        private bool textInputEnabled;
        private string clipboardText = string.Empty;
        private readonly UwpGravityInput? gravity;
        public UwpInput(CoreWindow window, Func<double> scale, DisplayInformation? gravityDisplay)
        {
            this.scale = scale;
            this.window = window;
            if (gravityDisplay != null) gravity = new(gravityDisplay);
            int touchCount = (int)new TouchCapabilities().Contacts;
            MaximumTouchCount = touchCount > 0 ? touchCount : null;
            window.KeyDown += OnKeyDown;
            window.KeyUp += OnKeyUp;
            window.CharacterReceived += OnCharacterReceived;
            window.PointerEntered += OnPointerMoved;
            window.PointerPressed += OnPointerPressed;
            window.PointerMoved += OnPointerMoved;
            window.PointerReleased += OnPointerReleased;
            window.PointerWheelChanged += OnPointerWheel;
            window.PointerExited += OnPointerExited;
            window.PointerCaptureLost += OnPointerCancelled;
        }

        public System.Numerics.Vector3? GetGravity() => gravity?.Read();
        internal void SetGravityActive(bool active) => gravity?.SetActive(active);

        private void OnKeyDown(CoreWindow sender, KeyEventArgs args) => SetKey(args, true);
        private void OnKeyUp(CoreWindow sender, KeyEventArgs args) => SetKey(args, false);
        private void OnCharacterReceived(CoreWindow sender, CharacterReceivedEventArgs args)
        {
            if (Enabled && Rune.TryCreate((int)args.KeyCode, out Rune character) && !Rune.IsControl(character))
            {
                TextInput?.Invoke(this, new TextInputReceivedEventArgs(character.ToString()));
                args.Handled = true;
            }
        }

        private void OnPointerMoved(CoreWindow sender, PointerEventArgs args) => HandlePointer(args.CurrentPoint, InputTouchState.Moved);
        private void OnPointerPressed(CoreWindow sender, PointerEventArgs args) => HandlePointer(args.CurrentPoint, InputTouchState.Pressed);
        private void OnPointerReleased(CoreWindow sender, PointerEventArgs args) => HandlePointer(args.CurrentPoint, InputTouchState.Released);
        private void OnPointerWheel(CoreWindow sender, PointerEventArgs args) => HandlePointer(args.CurrentPoint, InputTouchState.Moved, true);
        private void OnPointerExited(CoreWindow sender, PointerEventArgs args)
        {
            if (args.CurrentPoint.PointerDevice.PointerDeviceType != PointerDeviceType.Mouse || !mouseCaptured) CancelPointer(args.CurrentPoint);
        }

        private void OnPointerCancelled(CoreWindow sender, PointerEventArgs args)
        {
            if (args.CurrentPoint.PointerDevice.PointerDeviceType == PointerDeviceType.Mouse) mouseCaptured = false;
            CancelPointer(args.CurrentPoint);
        }

        public void Dispose()
        {
            window.KeyDown -= OnKeyDown;
            window.KeyUp -= OnKeyUp;
            window.CharacterReceived -= OnCharacterReceived;
            window.PointerEntered -= OnPointerMoved;
            window.PointerPressed -= OnPointerPressed;
            window.PointerMoved -= OnPointerMoved;
            window.PointerReleased -= OnPointerReleased;
            window.PointerWheelChanged -= OnPointerWheel;
            window.PointerExited -= OnPointerExited;
            window.PointerCaptureLost -= OnPointerCancelled;
            StopTextInput();
            Reset();
        }

        public int? MaximumTouchCount { get; }
        public bool SupportsOrderedInput => true;
        public bool Enabled => textInputEnabled;
        public int VirtualKeyboardHeight => 0;

        public event EventHandler<TextInputReceivedEventArgs>? TextInput;
        public event EventHandler<TextCompositionEventArgs> TextComposition
        {
            add
            {
            }

            remove
            {
            }
        }

        public void StartTextInput(TextInputState state) => textInputEnabled = true;
        public void UpdateTextInputState(TextInputState state)
        {
        }

        public void StopTextInput() => textInputEnabled = false;
        public string GetClipboardText() => clipboardText;
        public void SetClipboardText(string text) => _ = TrySetClipboardTextAsync(text);
        public Task<string> TryGetClipboardTextAsync() => OnClipboardThread(async () =>
        {
            DataPackageView contents = Clipboard.GetContent();
            return contents.Contains(StandardDataFormats.Text) ? await contents.GetTextAsync() : string.Empty;
        }, (string)null);

        public Task<bool> TrySetClipboardTextAsync(string text) => OnClipboardThread(() =>
        {
            var package = new DataPackage();
            package.SetText(text ?? string.Empty);
            Clipboard.SetContent(package);
            clipboardText = text ?? string.Empty;
            return Task.FromResult(true);
        }, false);

        private async Task<T> OnClipboardThread<T>(Func<Task<T>> operation, T failure)
        {
            try
            {
                if (window.Dispatcher.HasThreadAccess) return await operation();
                var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
                await window.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, async () =>
                {
                    try { result.TrySetResult(await operation()); }
                    catch (Exception) { result.TrySetResult(failure); }
                });
                return await result.Task;
            }
            catch (Exception) { return failure; }
        }

        public InputKeyboardState GetKeyboardState() => new(keys);
        public InputMouseState GetMouseState() => mouse;
        public bool TryDequeueInputEvent(out InputEvent inputEvent) => events.TryDequeue(out inputEvent);
        public InputGamePadState GetGamePadState() => GetGamePadPair().Primary;
        public InputGamePadPair GetGamePadPair() => GetGamePads().Pair;
        public InputGamePadFrame GetGamePads()
        {
            IReadOnlyList<Gamepad> gamepads = Gamepad.Gamepads;
            InputGamePadFrame frame = default;
            for (int i = 0; i < Math.Min(gamepads.Count, InputGamePadFrame.Capacity); i++) frame[i] = ReadGamepad(gamepads[i]);
            return frame;
        }

        public IReadOnlyList<InputTouch> GetTouchState()
        {
            stationaryTouches.Clear();
            foreach ((int id, InputPoint position) in touches)
            {
                stationaryTouches.Add(new InputTouch(id, position, position, true, InputTouchState.Moved));
            }

            return stationaryTouches;
        }

        public void SetTouchDisplaySize(int width, int height)
        {
        }

        public void Reset()
        {
            foreach (var pad in Gamepad.Gamepads)
                if (gamepadIds.TryGetValue(pad, out var device)) device.Motors.Dispose();
            ReleaseMouseCapture();
            touches.Clear();
            keys.Clear();
            mouse = mouse with
            {
                LeftButton = InputButtonState.Released,
                RightButton = InputButtonState.Released,
                XButton1 = default, XButton2 = default, MiddleButton = InputButtonState.Released
            };
            events.Clear();
            events.Enqueue(new InputEvent { Kind = InputEventKind.Reset, MouseState = mouse });
        }

        private void SetKey(KeyEventArgs args, bool down)
        {
            // Both enums use Windows virtual-key values. Gamepad buttons come from Windows.Gaming.Input.
            int virtualKey = (int)args.VirtualKey;
            if (virtualKey is < 8 or > 254 || virtualKey is >= 195 and <= 218)
            {
                return;
            }

            KeyCode key = virtualKey switch
            {
                162 or 163 => KeyCode.Control,
                164 or 165 => KeyCode.Menu,
                _ => (KeyCode)virtualKey
            };
            bool changed = down ? keys.Add(key) : keys.Remove(key);
            if (changed)
            {
                events.Enqueue(InputEvent.Keyboard(GetKeyboardState()));
            }
        }

        private void HandlePointer(PointerPoint point, InputTouchState state, bool wheelChanged = false)
        {
            double dpiScale = scale();
            InputPoint position = new((float)(point.Position.X * dpiScale), (float)(point.Position.Y * dpiScale));
            if (point.PointerDevice.PointerDeviceType == PointerDeviceType.Mouse)
            {
                CancelTouches();
                PointerPointProperties properties = point.Properties;
                bool trackButtons = mouse.AnyButtonPressed || state == InputTouchState.Pressed;
                int wheelDelta = wheelChanged ? properties.MouseWheelDelta : 0;
                mouse = mouse with
                {
                    Position = position,
                    LeftButton = trackButtons && properties.IsLeftButtonPressed ? InputButtonState.Pressed : InputButtonState.Released,
                    RightButton = trackButtons && properties.IsRightButtonPressed ? InputButtonState.Pressed : InputButtonState.Released,
                    XButton1 = trackButtons && properties.IsXButton1Pressed ? InputButtonState.Pressed : default,
                    XButton2 = trackButtons && properties.IsXButton2Pressed ? InputButtonState.Pressed : default,
                    MiddleButton = trackButtons && properties.IsMiddleButtonPressed ? InputButtonState.Pressed : InputButtonState.Released,
                    ScrollWheelValue = unchecked(mouse.ScrollWheelValue + (properties.IsHorizontalMouseWheel ? 0 : wheelDelta)),
                    HorizontalScrollWheelValue = unchecked(mouse.HorizontalScrollWheelValue + (properties.IsHorizontalMouseWheel ? wheelDelta : 0))
                };
                events.Enqueue(InputEvent.Mouse(mouse));
                if (state == InputTouchState.Pressed && mouse.AnyButtonPressed && !mouseCaptured)
                {
                    window.SetPointerCapture();
                    mouseCaptured = true;
                }
                else if (!mouse.AnyButtonPressed) ReleaseMouseCapture();
                return;
            }

            int id = unchecked((int)point.PointerId);
            if (state == InputTouchState.Pressed && point.IsInContact)
            {
                CancelMouse();
                touches[id] = position;
                events.Enqueue(InputEvent.Touch(new InputTouch(id, position, default, false, state)));
            }
            else if (touches.TryGetValue(id, out InputPoint previous))
            {
                if (state == InputTouchState.Moved)
                {
                    touches[id] = position;
                }
                else
                {
                    touches.Remove(id);
                }

                events.Enqueue(InputEvent.Touch(new InputTouch(id, position, previous, true, state)));
            }
        }

        private void CancelPointer(PointerPoint point)
        {
            if (point.PointerDevice.PointerDeviceType == PointerDeviceType.Mouse)
            {
                CancelMouse();
            }
            else if (touches.Remove(unchecked((int)point.PointerId), out InputPoint position))
            {
                events.Enqueue(InputEvent.Touch(new InputTouch(unchecked((int)point.PointerId), position, position, true, InputTouchState.Invalid)));
            }
        }

        private void CancelTouches()
        {
            foreach ((int id, InputPoint position) in touches)
            {
                events.Enqueue(InputEvent.Touch(new InputTouch(id, position, position, true, InputTouchState.Invalid)));
            }

            touches.Clear();
        }

        private void ReleaseMouseCapture()
        {
            if (!mouseCaptured) return;
            mouseCaptured = false;
            window.ReleasePointerCapture();
        }

        private void CancelMouse()
        {
            if (mouse.AnyButtonPressed)
            {
                mouse = mouse with
                {
                    LeftButton = InputButtonState.Released,
                    RightButton = InputButtonState.Released,
                    XButton1 = default, XButton2 = default, MiddleButton = InputButtonState.Released
                };
                events.Enqueue(new InputEvent { Kind = InputEventKind.CancelMouse });
                ReleaseMouseCapture();
            }
        }

        private InputGamePadState ReadGamepad(Gamepad gamepad)
        {
            int id = gamepadIds.GetValue(gamepad, _ => new GamepadId(++nextGamepadId, gamepad)).Value;
            GamepadReading reading = gamepad.GetCurrentReading();
            GamepadButtons buttons = reading.Buttons;
            InputGamePadButtons mapped = InputGamePadButtons.None;
            foreach ((GamepadButtons platform, InputGamePadButtons game) in ButtonMapping)
            {
                if ((buttons & platform) != 0)
                {
                    mapped |= game;
                }
            }

            return new InputGamePadState(id, mapped, new InputPoint((float)reading.LeftThumbstickX, (float)reading.LeftThumbstickY), (float)reading.LeftTrigger, (float)reading.RightTrigger, new InputPoint((float)reading.RightThumbstickX, (float)reading.RightThumbstickY));
        }

        private sealed class GamepadId(int value, Gamepad pad)
        {
            internal int Value => value;
            internal readonly GamepadVibrationTimer Motors = new((_, low, high) =>
            {
                try { pad.Vibration = new GamepadVibration { LeftMotor = low, RightMotor = high }; return true; }
                catch (Exception) { return false; }
            });
        }

        public bool SupportsGamepadVibration => true;
        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState pad) =>
            new(pad.IsConnected, null, GamepadRumble.DualMotor, (InputGamePadButtons)0xf3ff, GamepadAxes.All);

        public void SetGamepadVibration(int id, TimeSpan duration) => SetGamepadVibration(id, 0.5f, 0.5f, duration);
        public bool SetGamepadVibration(int id, float low, float high, TimeSpan duration)
        {
            foreach (var pad in Gamepad.Gamepads)
                if (gamepadIds.TryGetValue(pad, out var device) && device.Value == id)
                    return device.Motors.SetVibration(id, low, high, duration);
            return false;
        }
        private static readonly (GamepadButtons, InputGamePadButtons)[] ButtonMapping = [(GamepadButtons.DPadUp, InputGamePadButtons.DPadUp), (GamepadButtons.DPadDown, InputGamePadButtons.DPadDown), (GamepadButtons.DPadLeft, InputGamePadButtons.DPadLeft), (GamepadButtons.DPadRight, InputGamePadButtons.DPadRight), (GamepadButtons.Menu, InputGamePadButtons.Start), (GamepadButtons.View, InputGamePadButtons.Back), (GamepadButtons.LeftThumbstick, InputGamePadButtons.LeftStick), (GamepadButtons.RightThumbstick, InputGamePadButtons.RightStick), (GamepadButtons.LeftShoulder, InputGamePadButtons.LeftShoulder), (GamepadButtons.RightShoulder, InputGamePadButtons.RightShoulder), (GamepadButtons.A, InputGamePadButtons.A), (GamepadButtons.B, InputGamePadButtons.B), (GamepadButtons.X, InputGamePadButtons.X), (GamepadButtons.Y, InputGamePadButtons.Y)];
    }
}
