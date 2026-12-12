using WindEngine.Input;
using WindEngine.UI.TextEditing;

namespace WindEngine.UI.Controls;

public partial class UiTextInputNode
{
    private ITextInputHandler activeTextInput;
    private TextInputState lastInputState;
    private WeakReference<ITextInputGeometry> nativeGeometry;

    internal TextInputState GetTextInputState()
    {
        Rect scaledControl = LocalToScreenPixels(new(0, 0, Bounds.Width, Bounds.Height));
        Rect scaledCaret = LocalToScreenPixels(PrepareLayout().CaretRect);
        return new TextInputState(Text, SelectionStart, CursorIndex, MaxLength, ToTextInputRectangle(scaledControl), ToTextInputRectangle(scaledCaret), Multiline)
        {
            IsSecure = PasswordChar != '\0',
            IsComposing = this.IsComposing,
            GeometryReference = nativeGeometry ??= new(this)
        };
    }

    internal TextInputState ApplyTextInputEdit(TextInputEdit edit)
    {
        characterInput.Reset();
        ApplyChange(editor.ApplyNativeEdit(edit));
        return GetTextInputState();
    }

    internal void ApplyTextComposition(TextCompositionEventArgs composition)
    {
        if (composition == null) return;
        characterInput.Reset();
        editor.Compose(composition);
        if (IsComposing)
        {
            pendingCut = null;
            pendingPaste = null;
        }
        ApplyChange(TextEditChange.Composition);
    }

    private bool ClearComposition(bool invalidate)
    {
        if (editor.CancelComposition() == TextEditChange.None) return false;
        if (invalidate) InvalidateVisual();
        return true;
    }

    internal void CancelPendingInput()
    {
        characterInput.Reset();
        enterKeyHeld = false;
        pendingCut = null;
        pendingPaste = null;
        if (ClearComposition(true)) SyncNativeTextInputState();
    }

    internal void CommitTextInput(string value)
    {
        characterInput.Reset();
        if (!Multiline && value is "\r" or "\n")
        {
            if (!IsComposing && !enterKeyHeld) Submitted?.Invoke(this, Text);
            return;
        }
        ClearComposition(true);
        InsertText(value);
        SyncNativeTextInputState();
    }

    protected override void OnFocusChanged(bool focused)
    {
        base.OnFocusChanged(focused);
        characterInput.Reset();
        enterKeyHeld = false;
        if (focused)
        {
            Services?.BeginTextInputCapture();
            activeTextInput = Services?.TextInput;
            activeTextInput?.StartTextInput(lastInputState = GetTextInputState());
        }
        else
        {
            EndPointerSelection();
            ClearComposition(false);
            pendingCut = null;
            pendingPaste = null;
            // A popup may already have been detached from its services when focus is restored.
            var handler = activeTextInput;
            activeTextInput = null;
            lastInputState = null;
            handler?.StopTextInput();
        }

        InvalidateVisual();
    }

    public override void OnUnreachable()
    {
        SetFocused(false);
        base.OnUnreachable();
    }

    internal void SyncNativeTextInputState()
    {
        if (!IsFocused || activeTextInput is not { Enabled: true } handler) return;
        var state = GetTextInputState();
        if (lastInputState is { } prior && prior.CaretRectangle == state.CaretRectangle && prior.ControlRectangle == state.ControlRectangle &&
            prior.SelectionAnchor == state.SelectionAnchor && prior.SelectionCaret == state.SelectionCaret && prior.Multiline == state.Multiline &&
            prior.MaxLength == state.MaxLength && prior.IsSecure == state.IsSecure &&
            prior.IsComposing == state.IsComposing && prior.Text == state.Text) return;
        if (lastInputState is { } before && (before.Text != state.Text ||
            before.SelectionAnchor != state.SelectionAnchor || before.SelectionCaret != state.SelectionCaret))
            pendingPaste = null;
        lastInputState = state;
        handler.UpdateTextInputState(state);
    }

    private static TextInputRectangle ToTextInputRectangle(Rect rectangle)
    {
        return new TextInputRectangle(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height);
    }
}
