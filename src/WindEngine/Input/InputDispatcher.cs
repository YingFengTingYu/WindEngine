using WindEngine.App;
using WindEngine.Display;
using WindEngine.UI.Core;
using Matrix = System.Numerics.Matrix3x2;

namespace WindEngine.Input;

/// <summary>Drains one host on the application thread. Publishes state before UI routing and game observers.</summary>
public sealed class InputDispatcher : IDisposable
{
    private readonly IInputSource source;
    private readonly UiManager ui;
    private readonly ITextInputHandler text;
    private readonly AppLoop loop;
    private readonly PointerTimeline pointers;
    private readonly int threadId = Environment.CurrentManagedThreadId;
    private readonly Dictionary<int, InputTouch> activeTouches = new();
    private Viewport mouseViewport;
    private System.Numerics.Vector2 mouseLogical;
    private double timeSeconds;
    private int generation;
    private bool polling, resetting, disposed, stopped;
    private bool active = true;
    private bool Accepting => active && !stopped && !resetting;

    public TouchGestures Gestures { get; } = new();
    public InputController Controller { get; }
    public InputGamePadFrame Gamepads => Controller.Players;
    public InputKeyboardState Keyboard { get; private set; } = InputKeyboardState.Empty;
    /// <summary>Last dispatched mouse state, in drawable pixels.</summary>
    public InputMouseState Mouse { get; private set; }
    /// <summary>Current contacts, in drawable pixels.</summary>
    public IReadOnlyCollection<InputTouch> Touches => activeTouches.Values;
    public int? MaximumTouchCount => Accepting ? source.MaximumTouchCount : null;
    public const float StandardGravity = 9.80665f;
    /// <inheritdoc cref="IInputSource.GetGravity"/>
    public System.Numerics.Vector3? Gravity
    {
        get
        {
            VerifyAccess();
            return Accepting && source.GetGravity() is { } value && float.IsFinite(value.X) &&
                float.IsFinite(value.Y) && float.IsFinite(value.Z) ? value : null;
        }
    }

    public event Action<InputGamePadFrame> GamepadsPolled;
    public event Action<InputEvent> EventReceived;

    public InputDispatcher(IInputSource source, UiManager ui, AppLoop loop = null, TimeProvider clock = null)
    {
        loop?.VerifyAccess();
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.ui = ui ?? throw new ArgumentNullException(nameof(ui));
        this.loop = loop;
        clock ??= TimeProvider.System;
        pointers = new(clock);
        Controller = new(source, ui.Services.Registry, clock);
        text = ui.Services.TextInput;
        if (text == null) return;
        try
        {
            text.TextInput += OnText;
            text.TextComposition += OnComposition;
            if (text is ITextInputEditHandler editor) editor.TextEdit += OnEdit;
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, Dispose);
        }
    }

    private void VerifyAccess()
    {
        if (threadId != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Use the owning application's input thread.");
    }

    public InputGamePadState GetGamepad(int player, StickDeadZone left = default, StickDeadZone right = default)
    {
        var pad = Gamepads[player];
        return pad with { LeftStick = left.Apply(pad.LeftStick), RightStick = right.Apply(pad.RightStick) };
    }

    public GamepadCapabilities GetGamepadCapabilities(int player) => Controller.GetCapabilities(player);

    /// <summary>Replace a player's effect. Motor strengths range from zero to one. Duration is limited to five seconds.</summary>
    public bool SetGamepadVibration(int player, float leftMotor, float rightMotor, TimeSpan duration) =>
        Accepting && Controller.Play(player, leftMotor, rightMotor, duration);

    /// <summary>Optional logical-to-scene transform for all pointer consumers. Does not alter device samples.</summary>
    public Matrix PointerTransform
    {
        get => pointers.Transform;
        set
        {
            VerifyAccess();
            if (!stopped) pointers.SetTransform(value, ui.Services.Viewport, Accepting && source.SupportsOrderedInput);
        }
    }

    internal void BeforeViewportChange(Viewport previous)
    {
        if (Accepting && source.SupportsOrderedInput) pointers.Record(previous);
    }

    public void Poll(TimeSpan elapsed)
    {
        VerifyAccess();
        if (!Accepting || polling) return;
        using var scope = loop?.Enter() ?? default;
        polling = true;
        timeSeconds += Math.Max(0, elapsed.TotalSeconds);
        pointers.StartFrame(timeSeconds);
        int version = generation;
        try
        {
            if (source.SupportsOrderedInput) Drain(version);
            else PollSnapshots(version);
            if (generation != version) return;
            Gestures.Advance(timeSeconds);
            var frame = source.GetGamePads();
            if (generation != version) return;
            Controller.Publish(frame, source.ActiveGamepadId);
            if (generation != version) return;
            var navigation = Controller.ActiveGamepad;
            if (source is IUiGamepadMapping mapping && navigation.IsConnected && !navigation.IsKeyboard)
                navigation = mapping.ForNavigation(navigation);
            ui.HandleGamepadState(navigation, timeSeconds);
            if (generation != version) return;
            Notify(GamepadsPolled, Gamepads, version);
        }
        catch (Exception error)
        {
            if (generation == version) throw DisposalBatch.Preserve(error, Reset);
            throw;
        }
        finally
        {
            polling = false;
        }
    }

    // Native editors may require a synchronous answer after a queued click or shortcut.
    internal void FlushPendingEvents()
    {
        VerifyAccess();
        if (!Accepting || polling || !source.SupportsOrderedInput) return;
        using var scope = loop?.Enter() ?? default;
        polling = true;
        int version = generation;
        try { Drain(version, betweenFrames: true); }
        catch (Exception error)
        {
            if (generation == version) throw DisposalBatch.Preserve(error, Reset);
            throw;
        }
        finally { polling = false; }
    }

    private void Drain(int version, bool betweenFrames = false)
    {
        while (generation == version && source.TryDequeueInputEvent(out var input))
        {
            if (generation != version) return;
            if (input.Kind == InputEventKind.Keyboard && Keyboard.SameKeys(input.KeyboardState)) continue;
            Route(input, version, betweenFrames);
        }
        if (generation == version) pointers.ClearHistory();
    }

    private void PollSnapshots(int version)
    {
        bool queued = false;
        while (generation == version && source.TryDequeueMouseState(out var mouse))
        {
            if (generation != version) return;
            Route(InputEvent.Mouse(mouse), version);
            queued = true;
        }
        if (generation != version) return;
        if (!queued) Route(InputEvent.Mouse(source.GetMouseState()), version);
        if (generation != version) return;
        var keyboard = source.GetKeyboardState();
        if (!Keyboard.SameKeys(keyboard)) Route(InputEvent.Keyboard(keyboard), version);
        if (generation != version) return;
        var touches = source.GetTouchState();
        for (int i = 0; generation == version && i < touches.Count; i++)
            Route(InputEvent.Touch(touches[i]), version);
    }

    public void Dispatch(InputEvent input)
    {
        VerifyAccess();
        if (!Accepting) return;
        using var scope = loop?.Enter() ?? default;
        int version = generation;
        try
        {
            if (input.Kind == InputEventKind.Reset)
            {
                version = ++generation;
                ClearState(input.MouseState, discard: true);
                if (generation == version) Notify(EventReceived, input, version);
                return;
            }
            Route(input, version);
        }
        catch (Exception error)
        {
            if (generation == version) throw DisposalBatch.Preserve(error, Reset);
            throw;
        }
    }

    private void Route(InputEvent input, int version, bool betweenFrames = false)
    {
        if (generation != version) return;
        bool handled = false;
        switch (input.Kind)
        {
            case InputEventKind.Keyboard:
                var keyboard = input.KeyboardState ?? throw new ArgumentException("Missing keyboard snapshot.", nameof(input));
                var previous = Keyboard;
                Keyboard = keyboard;
                var keys = ui.Services.KeyDown;
                BclCompat.Clear(keys);
                foreach (var key in keyboard.PressedKeys)
                    if ((uint)key < keys.Length) keys[(int)key] = true;
                foreach (var key in previous.PressedKeys)
                {
                    if (generation != version) return;
                    if (keyboard.IsKeyUp(key)) handled |= ui.HandleKeyUp(key);
                }
                foreach (var key in keyboard.PressedKeys)
                {
                    if (generation != version) return;
                    if (previous.IsKeyUp(key)) handled |= ui.HandleKeyDown(key);
                }
                break;
            case InputEventKind.Mouse:
                input = pointers.Project(input, ui.Services.Viewport);
                handled = RouteMouse(input, version);
                break;
            case InputEventKind.Touch:
                input = pointers.Project(input, ui.Services.Viewport);
                if (!Track(input.TouchState)) return;
                handled = RouteTouch(input, betweenFrames);
                break;
            case InputEventKind.Reset:
                // An in-band boundary does not invalidate subsequent events from the new session.
                ClearState(input.MouseState, discard: false);
                break;
            case InputEventKind.CancelMouse:
                ClearMouse(Mouse);
                ui.CancelMouseInput();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(input));
        }
        if (generation == version) Notify(EventReceived, input with { HandledByUI = handled }, version);
    }

#if !NET9_0_OR_GREATER
    // Cache each subscription snapshot without keeping unsubscribed handlers alive.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Delegate, Delegate[]> invocationLists = new();
#endif

    private void Notify<T>(Action<T> observers, T value, int version)
    {
#if NET9_0_OR_GREATER
        foreach (var observer in Delegate.EnumerateInvocationList(observers))
#else
        if (observers == null) return;
        foreach (Action<T> observer in invocationLists.GetValue(observers, static handlers => handlers.GetInvocationList()))
#endif
        {
            observer(value);
            if (generation != version) break;
        }
    }

    private bool RouteMouse(InputEvent input, int version)
    {
        var previous = Mouse;
        var mouse = Mouse = input.MouseState;
        bool moved = previous.Position != mouse.Position || mouseViewport != input.Viewport || mouseLogical != input.LogicalPosition;
        mouseViewport = input.Viewport;
        mouseLogical = input.LogicalPosition;
        float x = mouseLogical.X, y = mouseLogical.Y;
        bool inside = input.IsInsideViewport;
        bool handled = moved && ui.HandleMouseMove(x, y, inside);
        handled |= Button(mouse.LeftButton, previous.LeftButton, 1);
        handled |= Button(mouse.RightButton, previous.RightButton, -1);
        handled |= Button(mouse.MiddleButton, previous.MiddleButton, 3);
        int vertical = unchecked(mouse.ScrollWheelValue - previous.ScrollWheelValue);
        int horizontal = unchecked(mouse.HorizontalScrollWheelValue - previous.HorizontalScrollWheelValue);
        if (generation == version && (vertical != 0 || horizontal != 0))
            handled |= ui.HandleMouseWheel(vertical, horizontal, x, y, inside);
        return handled;

        bool Button(InputButtonState current, InputButtonState prior, int clicks)
        {
            if (generation != version || current == prior) return false;
            return current == InputButtonState.Pressed ? ui.HandleMouseDown(x, y, clicks, inside) : ui.HandleMouseUp(x, y, clicks, inside);
        }
    }

    private bool Track(InputTouch state)
    {
        switch (state.State)
        {
            case InputTouchState.Pressed: return activeTouches.TryAdd(state.Id, state);
            case InputTouchState.Moved:
                if (!activeTouches.ContainsKey(state.Id)) return false;
                activeTouches[state.Id] = state;
                return true;
            case InputTouchState.CanceledAll:
                activeTouches.Clear();
                return true;
            case InputTouchState.Invalid:
            case InputTouchState.Released: return activeTouches.Remove(state.Id);
            default: return false;
        }
    }

    private bool RouteTouch(InputEvent input, bool betweenFrames)
    {
        var state = input.TouchState;
        double sampleTime = pointers.TouchTime(input.EnqueueTimestamp, betweenFrames);
        Gestures.ContactChanged(state.Id, state.State, input.LogicalPosition, sampleTime);
        Touch touch = new()
        {
            IdEnt = state.Id,
            Location = new(input.LogicalPosition.X, input.LogicalPosition.Y),
            PreviousLocation = new(input.PreviousLogicalPosition.X, input.PreviousLogicalPosition.Y),
            Timestamp = sampleTime,
            TapCount = 1
        };
        switch (state.State)
        {
            case InputTouchState.Pressed:
                touch.Phase = TouchPhase.TouchBegan;
                return ui.HandleTouchBegan(touch, input.IsInsideViewport);
            case InputTouchState.Moved:
                touch.Phase = TouchPhase.TouchMoved;
                return ui.HandleTouchMoved(touch);
            case InputTouchState.Released:
                touch.Phase = TouchPhase.TouchEnded;
                return ui.HandleTouchEnded(touch);
            case InputTouchState.Invalid: ui.HandleTouchCanceled(touch); break;
            case InputTouchState.CanceledAll: ui.HandleTouchesCanceled(); break;
        }
        return false;
    }

    private void OnText(object sender, TextInputReceivedEventArgs args)
    {
        if (!Accepting) return;
        VerifyAccess();
        using var scope = loop?.Enter() ?? default;
        ui.GetFocusedTextInput()?.CommitTextInput(args.Text);
    }

    private void OnComposition(object sender, TextCompositionEventArgs args)
    {
        if (!Accepting) return;
        VerifyAccess();
        using var scope = loop?.Enter() ?? default;
        ui.GetFocusedTextInput()?.ApplyTextComposition(args);
    }

    private void OnEdit(object sender, TextInputEditEventArgs args)
    {
        if (!Accepting) return;
        VerifyAccess();
        using var scope = loop?.Enter() ?? default;
        args.AcceptedState = ui.GetFocusedTextInput()?.ApplyTextInputEdit(args.Edit) ?? TextInputState.CreateEmpty();
    }

    private void ClearMouse(InputMouseState baseline)
    {
        mouseViewport = null;
        Mouse = baseline.Canceled();
    }

    private void ClearState(InputMouseState baseline, bool discard, bool syncWheel = false)
    {
        resetting = true;
        try
        {
            Gestures.Reset();
            activeTouches.Clear();
            Keyboard = InputKeyboardState.Empty;
            ClearMouse(baseline);
            BclCompat.Clear(ui.Services.KeyDown);
            DisposalBatch cleanup = new();
            Controller.Reset(cleanup);
            if (discard)
            {
                pointers.Reset(timeSeconds);
                cleanup.Run(source.DiscardPendingInput);
                if (syncWheel) cleanup.Run(() => ClearMouse(source.GetMouseState()));
            }
            cleanup.Run(ui.CancelInput);
            cleanup.ThrowIfFailed("Input reset failed.");
        }
        finally { resetting = false; }
    }

    public void Reset()
    {
        VerifyAccess();
        if (stopped || resetting) return;
        using var scope = loop?.Enter() ?? default;
        generation++;
        ClearState(Mouse, discard: true, syncWheel: true);
    }

    internal void SetActive(bool value)
    {
        if (stopped) return;
        active = value;
        Reset();
        if (!active) Notify(EventReceived, new InputEvent { Kind = InputEventKind.Reset, MouseState = Mouse }, generation);
    }

    internal void Stop()
    {
        if (stopped) return;
        stopped = true;
        generation++;
        Controller.Disable();
    }

    public void Dispose()
    {
        VerifyAccess();
        if (disposed) return;
        disposed = true;
        Stop();
        EventReceived = null;
        GamepadsPolled = null;
        DisposalBatch cleanup = new();
        if (text != null)
        {
            cleanup.Run(() => text.TextInput -= OnText);
            cleanup.Run(() => text.TextComposition -= OnComposition);
            if (text is ITextInputEditHandler editor) cleanup.Run(() => editor.TextEdit -= OnEdit);
        }
        if (!resetting) cleanup.Run(() => ClearState(Mouse, discard: true));
        cleanup.ThrowIfFailed("Input cleanup failed.");
    }
}
