using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using WindEngine.Input;
using KeyboardOptions = Avalonia.Input.TextInput.TextInputOptions;
using EditCommand = WindEngine.UI.Controls.UiTextInputNode.EditCommand;

namespace WindEngine.Hosts.Avalonia;

internal sealed class AvaloniaTextInput(WindEngineView view, AvaloniaInputSource input)
    : TextInputMethodClient, ITextInputEditHandler, IAsyncClipboardHandler, IAsyncClipboardReader, ISoftwareKeyboardHandler
{
    private TextInputRectangle caret;
    private string surrounding = string.Empty;
    private TextSelection selection;
    private bool secure;
    private int session;
    private (WindEngine.Input.TextInputOptions Options, bool Multiline, bool Secure)? hints;
    public bool Enabled { get; private set; }
    public int VirtualKeyboardHeight
    {
        get
        {
            var top = TopLevel.GetTopLevel(view);
            if (top?.InputPane is not { State: InputPaneState.Open } pane ||
                view.TranslatePoint(default, top) is not { } origin) return 0;
            var overlap = pane.OccludedRect.Intersect(new global::Avalonia.Rect(origin, view.Bounds.Size));
            return overlap.Bottom >= origin.Y + view.Bounds.Height - 0.5
                ? (int)Math.Ceiling(overlap.Height * view.Scaling) : 0;
        }
    }

    private string clipboardText = string.Empty;
    public string GetClipboardText() => clipboardText;
    public void SetClipboardText(string text) => _ = TrySetClipboardTextAsync(text);

    public async Task<string?> TryGetClipboardTextAsync()
    {
        var clipboard = TopLevel.GetTopLevel(view)?.Clipboard;
        if (clipboard == null) return clipboardText;
        var text = await clipboard.TryGetTextAsync();
        clipboardText = text ?? string.Empty;
        return text;
    }

    public async Task<bool> TrySetClipboardTextAsync(string text)
    {
        try
        {
            if (TopLevel.GetTopLevel(view)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
            clipboardText = text;
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine(e);
            return false;
        }
    }
    public event EventHandler<TextInputReceivedEventArgs>? TextInput;
    public event EventHandler<TextCompositionEventArgs>? TextComposition;
    public event EventHandler<TextInputEditEventArgs>? TextEdit;
    public override Visual TextViewVisual => view;
    public override bool SupportsPreedit => true;
    public override bool SupportsSurroundingText => Enabled && !secure;
    public override string SurroundingText => surrounding;
    public override TextSelection Selection
    {
        get => selection;
        set
        {
            if (!SupportsSurroundingText) return;
            int start = TextInputState.NormalizeUtf16Index(surrounding, value.Start);
            int end = TextInputState.NormalizeUtf16Index(surrounding, value.End);
            EnqueueEdit(() =>
            {
                if (!SupportsSurroundingText) return;
                var args = new TextInputEditEventArgs(TextInputEdit.SetSelection(start, end));
                TextEdit?.Invoke(this, args);
            });
        }
    }

    public override void ExecuteContextMenuAction(ContextMenuAction action)
    {
        EditCommand? command = action switch
        {
            ContextMenuAction.Copy => EditCommand.Copy,
            ContextMenuAction.Cut => EditCommand.Cut,
            ContextMenuAction.Paste => EditCommand.Paste,
            ContextMenuAction.SelectAll => EditCommand.SelectAll,
            _ => null
        };
        if (command is { } edit)
            EnqueueEdit(() => WindEngine.App.Application.Current?.UI.GetFocusedTextInput()?.ExecuteEditCommand(edit));
    }

    private void EnqueueEdit(Action action)
    {
        if (!Enabled) return;
        int owner = session;
        input.EnqueueText(() =>
        {
            if (Enabled && owner == session) action();
        });
    }

    public void RequestSoftwareKeyboard(bool fromTouch)
    {
        if (Enabled && fromTouch) RaiseInputPaneActivationRequested();
    }

    public override global::Avalonia.Rect CursorRectangle
    {
        get
        {
            double scale = view.Scaling;
            return new(caret.X / scale, caret.Y / scale, caret.Width / scale, caret.Height / scale);
        }
    }

    public void StartTextInput(TextInputState state)
    {
        if (!Enabled) session++;
        Enabled = true;
        UpdateTextInputState(state);
    }

    public void UpdateTextInputState(TextInputState state)
    {
        if (!Enabled) return;
        var nextHints = (state.Options, state.Multiline, state.IsSecure);
        bool optionsChanged = hints != nextHints;
        secure = state.IsSecure;
        // Never expose passwords to an input method's surrounding-text queries.
        string text = secure ? string.Empty : state.Text;
        TextSelection range = secure ? default : new(state.SelectionAnchor, state.SelectionCaret);
        bool textChanged = surrounding != text;
        bool rangeChanged = selection != range;
        bool moved = caret != state.CaretRectangle;
        surrounding = text;
        selection = range;
        caret = state.CaretRectangle;
        if (optionsChanged)
        {
            hints = nextHints;
            ApplyOptions(state);
            Requery();
        }
        if (textChanged) RaiseSurroundingTextChanged();
        if (rangeChanged) RaiseSelectionChanged();
        if (moved) RaiseCursorRectangleChanged();
    }

    private void ApplyOptions(TextInputState state)
    {
        var options = state.Options;
        KeyboardOptions.SetIsSensitive(view, secure);
        KeyboardOptions.SetMultiline(view, state.Multiline);
        KeyboardOptions.SetShowSuggestions(view, secure ? false : options.Suggestions ?? options.AutoCorrect);
        if (secure || options.AutoCapitalize.HasValue)
            KeyboardOptions.SetAutoCapitalization(view, !secure && options.AutoCapitalize == true);
        else
            view.ClearValue(KeyboardOptions.AutoCapitalizationProperty);
        KeyboardOptions.SetContentType(view, secure ? TextInputContentType.Password : options.KeyboardType switch
        {
            TextKeyboardType.Number => TextInputContentType.Digits,
            TextKeyboardType.Decimal or TextKeyboardType.Phone => TextInputContentType.Number,
            TextKeyboardType.Email => TextInputContentType.Email,
            TextKeyboardType.Url => TextInputContentType.Url,
            _ => TextInputContentType.Normal
        });
        KeyboardOptions.SetReturnKeyType(view, options.ReturnKeyType switch
        {
            TextReturnKeyType.Done => TextInputReturnKeyType.Done,
            TextReturnKeyType.Next => TextInputReturnKeyType.Next,
            TextReturnKeyType.Go => TextInputReturnKeyType.Go,
            TextReturnKeyType.Search => TextInputReturnKeyType.Search,
            TextReturnKeyType.Send => TextInputReturnKeyType.Send,
            TextReturnKeyType.Return => TextInputReturnKeyType.Return,
            _ => TextInputReturnKeyType.Default
        });
    }

    public void StopTextInput()
    {
        if (!Enabled) return;
        Enabled = false;
        hints = null;
        selection = default;
        surrounding = string.Empty;
        caret = default;
        Requery();
    }

    private void Requery() => view.RaiseEvent(new TextInputMethodClientRequeryRequestedEventArgs
        { RoutedEvent = InputMethod.TextInputMethodClientRequeryRequestedEvent });

    public override void SetPreeditText(string? text) => SetPreeditText(text, null);
    public override void SetPreeditText(string? text, int? cursorPos) => EnqueueEdit(() =>
    {
        TextComposition?.Invoke(this, new(text, cursorPos ?? text?.Length ?? 0, 0));
    });

    public void Commit(string text)
    {
        // A pointer press in the queue can open the first editor before this commit.
        // Once a session exists, never redirect its delayed commit to a different editor.
        if (Enabled) EnqueueEdit(() => TextInput?.Invoke(this, new(text)));
        else input.EnqueueText(() =>
        {
            if (Enabled) TextInput?.Invoke(this, new(text));
        });
    }
}
