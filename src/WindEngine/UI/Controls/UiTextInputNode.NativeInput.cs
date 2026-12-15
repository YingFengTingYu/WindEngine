using WindEngine.Input;
using WindEngine.UI.Geometry;
using WindEngine.UI.TextEditing;

namespace WindEngine.UI.Controls;

public partial class UiTextInputNode
{
    internal UiTextInputSession Session { get; set; }
    internal ITextInputHandler ActiveTextInput => Session?.HandlerFor(this);
    private WeakReference<ITextInputGeometry> nativeGeometry;

    internal UiRect GetKeyboardAvoidanceBounds(float availableHeight)
    {
        var bounds = GetAbsoluteBounds();
        if (!Multiline || bounds.Height <= availableHeight) return bounds;

        // The entire editor cannot fit. Follow the displayed caret, including uncommitted IME text.
        var caret = LocalToAbsolute(PrepareLayout().CaretRect);
        return caret.Bottom > bounds.Top && caret.Top < bounds.Bottom ? caret : bounds;
    }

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
        if (focused) Services?.TextSession.Select(this);
        else if (Session != null) Session.Release(this);
        else EndTextSession();
        InvalidateVisual();
    }

    internal void EndTextSession()
    {
        Session = null;
        EndPointerSelection();
        CancelPendingInput();
    }

    internal void SyncNativeTextInputState() => Session?.Sync(this);

    private static TextInputRectangle ToTextInputRectangle(Rect rectangle)
    {
        return new TextInputRectangle(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height);
    }
}
