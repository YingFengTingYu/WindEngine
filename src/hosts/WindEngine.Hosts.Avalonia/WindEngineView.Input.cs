using Avalonia.Input;
using WindEngine.Input;

namespace WindEngine.Hosts.Avalonia;

public partial class WindEngineView
{
    private readonly HashSet<IPointer> captured = [];

    private AvaloniaInputSource? Input => IsRunning && !IsPaused && IsEffectivelyVisible ? host?.Input : null;

    private void ReleasePointers()
    {
        foreach (var pointer in captured.ToArray())
            if (pointer.Captured == this) pointer.Capture(null);
        captured.Clear();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        ReleasePointers();
        Input?.Reset();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Input?.SetKey(e.Key, true) == true) e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (Input?.SetKey(e.Key, false) == true) e.Handled = true;
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (Input == null || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
        host!.Text.Commit(e.Text);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Input == null) return;
        Focus();
        e.Pointer.Capture(this);
        captured.Add(e.Pointer);
        Forward(e, InputTouchState.Pressed);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Forward(e, InputTouchState.Moved);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        Forward(e, InputTouchState.Released);
        if (e.Pointer.Type != PointerType.Touch && Input?.GetMouseState().AnyButtonPressed == true) return;
        if (captured.Remove(e.Pointer) && e.Pointer.Captured == this) e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Forward(e, InputTouchState.Moved, e.Delta.X, e.Delta.Y);
    }

    private void Forward(PointerEventArgs e, InputTouchState state, double dx = 0, double dy = 0)
    {
        if (Input is not { } input) return;
        var point = e.GetCurrentPoint(this);
        double scale = Scaling;
        InputPoint pixel = new((float)(point.Position.X * scale), (float)(point.Position.Y * scale));
        if (e.Pointer.Type == PointerType.Touch)
            input.Touch(e.Pointer.Id, pixel, state);
        else
            input.Mouse(pixel, point.Properties, dx, dy);
        e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (e.Pointer.Type != PointerType.Touch && e.Pointer.Captured != this) Input?.CancelMouse();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!captured.Remove(e.Pointer)) return;
        if (e.Pointer.Type == PointerType.Touch) Input?.Touch(e.Pointer.Id, default, InputTouchState.Invalid);
        else Input?.CancelMouse();
    }
}
