using Windows.UI.Core;
using Windows.UI.Text.Core;
using Windows.UI.ViewManagement;
using WindEngine.UI.Input;

namespace WindEngine.Platforms.Uwp;

internal sealed partial class UwpInput
{
    private readonly InputPane inputPane;
    private readonly UwpTextComposition composition = new();
    private CoreTextEditContext? editContext;
    private TextInputState editor = TextInputState.CreateEmpty();
    private string nativeText = string.Empty;
    private CoreTextRange nativeSelection;
    private bool textInputActive;
    private bool publishingEdit;
    private bool syncPending;
    private bool layoutChanged;

    public bool Enabled { get; private set; }
    public int VirtualKeyboardHeight => Enabled ? (int)Math.Round(inputPane.OccludedRect.Height * scale()) : 0;
    public event EventHandler<TextInputReceivedEventArgs>? TextInput;
    public event EventHandler<TextCompositionEventArgs>? TextComposition;
    public event EventHandler<TextInputEditEventArgs>? TextEdit;

    public void StartTextInput(TextInputState state)
    {
        Enabled = false;
        CloseEditContext();
        Enabled = true;
        editor = state;
        OpenEditContext();
    }

    public void UpdateTextInputState(TextInputState state)
    {
        var previous = editor;
        editor = state;
        layoutChanged |= previous.CaretRectangle != state.CaretRectangle || previous.ControlRectangle != state.ControlRectangle;
        if (publishingEdit || editContext is null) return;

        if (previous.IsSecure != state.IsSecure || composition.Active &&
            (previous.IsComposing && !state.IsComposing || previous.Text != state.Text ||
                previous.SelectionAnchor != state.SelectionAnchor || previous.SelectionCaret != state.SelectionCaret))
        {
            // Leaving the old context discards its unfinished IME session.
            CloseEditContext();
            OpenEditContext();
        }
        else
        {
            SynchronizeEditor();
        }
    }

    public void StopTextInput()
    {
        if (!Enabled) return;
        Enabled = false;
        CloseEditContext();
        inputPane.TryHide();
    }

    internal void SetTextInputActive(bool active)
    {
        if (textInputActive == active) return;
        textInputActive = active;
        if (active) OpenEditContext();
        else
        {
            CloseEditContext();
            if (Enabled) inputPane.TryHide();
        }
    }

    bool ISoftwareKeyboardHandler.RequestOnTouchRelease => true;

    void ISoftwareKeyboardHandler.RequestSoftwareKeyboard(UiPointerKind pointerKind)
    {
        if (pointerKind != UiPointerKind.Touch) return;
        OpenEditContext();
        if (editContext != null) inputPane.TryShow();
    }

    private void OpenEditContext()
    {
        if (!Enabled || !textInputActive || editContext != null) return;
        var context = CoreTextServicesManager.GetForCurrentView().CreateEditContext();
        context.InputPaneDisplayPolicy = CoreTextInputPaneDisplayPolicy.Manual;
        context.InputScope = editor.IsSecure ? CoreTextInputScope.Password : CoreTextInputScope.Text;
        context.TextRequested += OnTextRequested;
        context.SelectionRequested += OnSelectionRequested;
        context.TextUpdating += OnTextUpdating;
        context.SelectionUpdating += OnSelectionUpdating;
        context.LayoutRequested += OnLayoutRequested;
        context.CompositionStarted += OnCompositionStarted;
        context.CompositionCompleted += OnCompositionCompleted;
        context.FocusRemoved += OnFocusRemoved;
        nativeText = editor.Text;
        nativeSelection = EditorSelection;
        layoutChanged = false;
        editContext = context;
        context.NotifyFocusEnter();
    }

    private void CloseEditContext(bool notify = true)
    {
        if (editContext is not { } context) return;
        editContext = null;
        syncPending = false;
        context.TextRequested -= OnTextRequested;
        context.SelectionRequested -= OnSelectionRequested;
        context.TextUpdating -= OnTextUpdating;
        context.SelectionUpdating -= OnSelectionUpdating;
        context.LayoutRequested -= OnLayoutRequested;
        context.CompositionStarted -= OnCompositionStarted;
        context.CompositionCompleted -= OnCompositionCompleted;
        context.FocusRemoved -= OnFocusRemoved;
        composition.Reset();
        if (notify) context.NotifyFocusLeave();
        if (Enabled && editor.IsComposing) PublishComposition(new(string.Empty, 0, 0));
    }

    private void OnFocusRemoved(CoreTextEditContext sender, object args)
    {
        if (sender != editContext) return;
        CloseEditContext(notify: false);
        if (editContext == null) inputPane.TryHide();
    }

    private void OnTextRequested(CoreTextEditContext sender, CoreTextTextRequestedEventArgs args)
    {
        var request = args.Request;
        if (sender != editContext) return;
        int start = Math.Clamp(request.Range.StartCaretPosition, 0, nativeText.Length);
        int end = Math.Clamp(request.Range.EndCaretPosition, start, nativeText.Length);
        request.Text = nativeText[start..end];
    }

    private void OnSelectionRequested(CoreTextEditContext sender, CoreTextSelectionRequestedEventArgs args)
    {
        if (sender == editContext) args.Request.Selection = nativeSelection;
    }

    private void OnTextUpdating(CoreTextEditContext sender, CoreTextTextUpdatingEventArgs args)
    {
        args.Result = CoreTextTextUpdatingResult.Failed;
        if (sender != editContext) return;
        int start = args.Range.StartCaretPosition, end = args.Range.EndCaretPosition;
        if (start < 0 || end < start || end > nativeText.Length ||
            TextInputState.NormalizeUtf16Index(nativeText, start) != start ||
            TextInputState.NormalizeUtf16Index(nativeText, end) != end)
            return;

        string text = args.Text ?? string.Empty;
        if (!composition.Active && text is ("\r" or "\n" or "\r\n"))
        {
            // The engine already handles a physical Return through CoreWindow.
            if (keys.Contains(KeyCode.Return)) return;
            if (!editor.Multiline)
            {
                TextInput?.Invoke(this, new TextInputReceivedEventArgs('\r'));
                return;
            }
        }

        // The correction is sent after the native callback. Until then the
        // system's ranges still refer to its previous buffer.
        if (!composition.Active && nativeText != editor.Text)
        {
            QueueSynchronization(sender);
            return;
        }

        nativeText = string.Concat(nativeText.AsSpan(0, start), text.AsSpan(), nativeText.AsSpan(end));
        nativeSelection = NormalizeSelection(args.NewSelection);
        args.Result = CoreTextTextUpdatingResult.Succeeded;
        if (composition.Active)
        {
            composition.Replace(start, end, text.Length);
            PublishComposition(composition.Preview(nativeText, nativeSelection.StartCaretPosition, nativeSelection.EndCaretPosition));
        }
        else
        {
            PublishEdit(sender, TextInputEdit.ReplaceRange(start, end, text, nativeSelection.StartCaretPosition, nativeSelection.EndCaretPosition));
        }
        QueueSynchronization(sender);
    }

    private void OnSelectionUpdating(CoreTextEditContext sender, CoreTextSelectionUpdatingEventArgs args)
    {
        args.Result = CoreTextSelectionUpdatingResult.Failed;
        if (sender != editContext || !composition.Active && nativeText != editor.Text) return;
        nativeSelection = NormalizeSelection(args.Selection);
        args.Result = CoreTextSelectionUpdatingResult.Succeeded;
        if (composition.Active)
            PublishComposition(composition.Preview(nativeText, nativeSelection.StartCaretPosition, nativeSelection.EndCaretPosition));
        else if (nativeSelection.StartCaretPosition != editor.SelectionStart || nativeSelection.EndCaretPosition != editor.SelectionEnd)
            PublishEdit(sender, TextInputEdit.SetSelection(nativeSelection.StartCaretPosition, nativeSelection.EndCaretPosition));
        QueueSynchronization(sender);
    }

    private void OnCompositionStarted(CoreTextEditContext sender, CoreTextCompositionStartedEventArgs args)
    {
        if (sender == editContext) composition.Start();
    }

    private void OnCompositionCompleted(CoreTextEditContext sender, CoreTextCompositionCompletedEventArgs args)
    {
        if (sender != editContext || !composition.Active) return;
        var edit = composition.Finish(editor.Text, nativeText, nativeSelection.StartCaretPosition, nativeSelection.EndCaretPosition);
        PublishComposition(new(string.Empty, 0, 0));
        if (sender == editContext && edit != null) PublishEdit(sender, edit);
        QueueSynchronization(sender);
    }

    private void PublishComposition(TextCompositionEventArgs args)
    {
        bool previous = publishingEdit;
        publishingEdit = true;
        try { TextComposition?.Invoke(this, args); }
        finally { publishingEdit = previous; }
    }

    private void PublishEdit(CoreTextEditContext sender, TextInputEdit edit)
    {
        var args = new TextInputEditEventArgs(edit);
        bool previous = publishingEdit;
        publishingEdit = true;
        try { TextEdit?.Invoke(this, args); }
        finally { publishingEdit = previous; }
        if (sender == editContext) editor = args.AcceptedState;
    }

    private void QueueSynchronization(CoreTextEditContext sender)
    {
        if (sender != editContext || syncPending) return;
        // Notify CoreText of engine-side corrections after returning from its callback.
        syncPending = true;
        _ = window.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
        {
            if (sender != editContext) return;
            syncPending = false;
            SynchronizeEditor();
        });
    }

    private void SynchronizeEditor()
    {
        if (editContext is not { } context) return;
        if (!composition.Active)
        {
            var selection = EditorSelection;
            if (nativeText != editor.Text)
            {
                CoreTextRange oldRange = Range(0, nativeText.Length);
                nativeText = editor.Text;
                nativeSelection = selection;
                context.NotifyTextChanged(oldRange, nativeText.Length, selection);
            }
            else if (nativeSelection.StartCaretPosition != selection.StartCaretPosition ||
                nativeSelection.EndCaretPosition != selection.EndCaretPosition)
            {
                nativeSelection = selection;
                context.NotifySelectionChanged(selection);
            }
        }
        if (layoutChanged && context == editContext)
        {
            layoutChanged = false;
            context.NotifyLayoutChanged();
        }
    }

    private void OnLayoutRequested(CoreTextEditContext sender, CoreTextLayoutRequestedEventArgs args)
    {
        if (sender != editContext) return;
        var request = args.Request;
        // The CoreWindow text service requests physical screen coordinates.
        var bounds = request.LayoutBounds;
        var caret = editor.CaretRectangle;
        var range = NormalizeSelection(request.Range);
        if (!composition.Active && editor.Geometry?.FirstRectangle(range.StartCaretPosition, range.EndCaretPosition) is { } geometry)
            caret = geometry.Rectangle;
        double dpi = scale();
        var windowBounds = window.Bounds;
        bounds.TextBounds = ToScreenRect(caret, windowBounds, dpi);
        bounds.ControlBounds = ToScreenRect(editor.ControlRectangle, windowBounds, dpi);
    }

    private CoreTextRange EditorSelection => Range(editor.SelectionStart, editor.SelectionEnd);

    private CoreTextRange NormalizeSelection(CoreTextRange selection)
    {
        int start = TextInputState.NormalizeUtf16Index(nativeText, selection.StartCaretPosition);
        int end = TextInputState.NormalizeUtf16Index(nativeText, selection.EndCaretPosition);
        return Range(start, Math.Max(start, end));
    }

    private static CoreTextRange Range(int start, int end) => new() { StartCaretPosition = start, EndCaretPosition = end };

    private static Windows.Foundation.Rect ToScreenRect(TextInputRectangle rectangle, Windows.Foundation.Rect windowBounds, double dpi) =>
        new(windowBounds.X * dpi + rectangle.X, windowBounds.Y * dpi + rectangle.Y,
            Math.Max(1, rectangle.Width), Math.Max(1, rectangle.Height));

}
