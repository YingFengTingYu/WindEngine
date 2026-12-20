using WindEngine.Input;
using WindEngine.App;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Tizen.NUI.Text;

namespace WindEngine.Platforms.Tizen;

/// <summary>The TV displays its own editable field and IME; the app owns committed text.</summary>
internal sealed class TizenTextInput(SynchronizationContext ui, Window window, Func<AppLoop> findLoop) :
    ITextInputEditHandler, ISoftwareKeyboardHandler, IAsyncClipboardHandler, IAsyncClipboardReader, IDisposable
{
    private const string PlainText = "text/plain";
    private volatile TextInputState state;
    private volatile bool disposed;
    private int version;
    private int keyboardHeight;
    // Everything below is accessed only through the NUI dispatcher.
    private TextField field;
    private TextEditor editor;
    private bool synchronizing;
    private bool queued;
    private TextInputState lastOnUi;
    private int appliedVersion;

    public bool Enabled => state != null && !disposed;
    public int VirtualKeyboardHeight => Volatile.Read(ref keyboardHeight);
    public event EventHandler<TextInputEditEventArgs> TextEdit;
    // The native view displays composition itself and reports edits; never replay a committed key.
    public event EventHandler<TextInputReceivedEventArgs> TextInput { add { } remove { } }
    public event EventHandler<TextCompositionEventArgs> TextComposition { add { } remove { } }

    public void StartTextInput(TextInputState next)
    {
        Interlocked.Increment(ref version);
        UpdateTextInputState(next);
    }

    public void UpdateTextInputState(TextInputState next)
    {
        state = next;
        int tag = Volatile.Read(ref version);
        ui.Post(_ =>
        {
            if (!Current(tag) || !ReferenceEquals(next, state) || lastOnUi == null) return;
            // Do not rewrite a native field for a geometry-only update; that would reset the IME.
            Apply(next);
        }, null);
    }

    public void RequestSoftwareKeyboard(bool fromTouch)
    {
        int tag = Volatile.Read(ref version);
        ui.Post(_ =>
        {
            if (!Current(tag) || state is not TextInputState current) return;
            Open(current, tag);
        }, null);
    }

    public void StopTextInput()
    {
        state = null;
        int tag = Interlocked.Increment(ref version);
        ui.Post(_ => { if (!disposed && tag == Volatile.Read(ref version)) Close(); }, null);
    }

    public bool ConsumesNativeKey(Key key)
    {
        if (lastOnUi == null || key.DeviceClass == DeviceClassType.Gamepad) return false;
        if (key.KeyPressedName is "XF86Back" or "Escape")
        {
            if (key.State == Key.StateType.Up) Close();
            return true;
        }
        return true;
    }

    private bool Current(int tag) => !disposed && tag == Volatile.Read(ref version) && Enabled;

    private void Open(TextInputState current, int tag)
    {
        if (appliedVersion != tag || lastOnUi == null)
        {
            Close();
            appliedVersion = tag;
            using Size2D size = window.WindowSize;
            float width = Math.Max(1, size.Width);
            float height = Math.Max(1, size.Height);
            View view;
            if (current.Multiline && !current.IsSecure)
            {
                editor = new TextEditor { Focusable = true, FocusableInTouch = true, PointSize = 22 };
                editor.TextChanged += (_, _) => QueueEdit();
                editor.CursorPositionChanged += (_, _) => QueueEdit();
                editor.SelectionChanged += (_, _) => QueueEdit();
                view = editor;
            }
            else
            {
                field = new TextField { Focusable = true, FocusableInTouch = true, PointSize = 22 };
                field.SetHiddenInput(new HiddenInput { Mode = current.IsSecure ? HiddenInputModeType.HideAll : HiddenInputModeType.HideNone });
                field.TextChanged += (_, _) => QueueEdit();
                field.CursorPositionChanged += (_, _) => QueueEdit();
                field.SelectionChanged += (_, _) => QueueEdit();
                view = field;
            }
            view.PositionX = width * .1f;
            view.PositionY = height * .10f;
            view.SizeWidth = width * .8f;
            view.SizeHeight = height * (editor == null ? .10f : .26f);
            view.BackgroundColor = global::Tizen.NUI.Color.White;
            window.Add(view);
            lastOnUi = current;
            Apply(current);
            FocusManager.Instance.SetCurrentFocusView(view);
            Context().Resized += OnKeyboardResize;
        }
        Context().Activate();
        Context().ShowInputPanel();
    }

    private InputMethodContext Context() => field != null ? field.GetInputMethodContext() : editor.GetInputMethodContext();
    private void OnKeyboardResize(object _, InputMethodContext.ResizedEventArgs e) => Volatile.Write(ref keyboardHeight, Math.Max(0, e.Resized));

    private void Apply(TextInputState next)
    {
        if (field == null && editor == null) return;
        synchronizing = true;
        try
        {
            int a = ToCodePoints(next.Text, next.SelectionStart), b = ToCodePoints(next.Text, next.SelectionEnd);
            int caret = ToCodePoints(next.Text, next.SelectionCaret);
            if (field != null)
            {
                if (field.Text != next.Text) field.Text = next.Text;
                if (a != b)
                {
                    if (field.SelectedTextStart != a || field.SelectedTextEnd != b) field.SelectText(a, b);
                }
                else if (field.PrimaryCursorPosition != caret || field.SelectedTextStart != field.SelectedTextEnd)
                { field.SelectNone(); field.PrimaryCursorPosition = caret; }
            }
            else
            {
                if (editor.Text != next.Text) editor.Text = next.Text;
                if (a != b)
                {
                    if (editor.SelectedTextStart != a || editor.SelectedTextEnd != b) editor.SelectText(a, b);
                }
                else if (editor.PrimaryCursorPosition != caret || editor.SelectedTextStart != editor.SelectedTextEnd)
                { editor.SelectNone(); editor.PrimaryCursorPosition = caret; }
            }
            lastOnUi = next;
        }
        finally { synchronizing = false; }
    }

    private void QueueEdit()
    {
        if (synchronizing || queued || lastOnUi == null) return;
        int tag = appliedVersion;
        queued = true;
        ui.Post(_ =>
        {
            queued = false;
            if (!Current(tag) || tag != appliedVersion || lastOnUi == null) return;
            string before = lastOnUi.Text;
            string actual = field?.Text ?? editor?.Text ?? string.Empty;
            int a = field?.SelectedTextStart ?? editor.SelectedTextStart;
            int b = field?.SelectedTextEnd ?? editor.SelectedTextEnd;
            if (a == b) a = b = field?.PrimaryCursorPosition ?? editor.PrimaryCursorPosition;
            a = ToUtf16(actual, a);
            b = ToUtf16(actual, b);
            if (actual == before && a == lastOnUi.SelectionStart && b == lastOnUi.SelectionEnd) return;
            int start = 0;
            while (start < Math.Min(before.Length, actual.Length) && before[start] == actual[start]) start++;
            start = Math.Min(TextInputState.NormalizeUtf16Index(before, start), TextInputState.NormalizeUtf16Index(actual, start));
            int end = before.Length, after = actual.Length;
            while (end > start && after > start && before[end - 1] == actual[after - 1]) { end--; after--; }
            if (end > 0 && end < before.Length && char.IsLowSurrogate(before[end])) { end++; after++; }
            TextInputEdit edit = actual == before ? TextInputEdit.SetSelection(a, b) :
                TextInputEdit.ReplaceRange(start, end, actual[start..after], a, b);
            var args = new TextInputEditEventArgs(edit);
            lastOnUi = new TextInputState(actual, a, b, int.MaxValue, default, default);
            findLoop()?.TryPost(() =>
            {
                if (!Current(tag)) return;
                TextEdit?.Invoke(this, args);
                // Applying a native edit can itself change focus and start a new session.
                if (Current(tag)) UpdateTextInputState(args.AcceptedState);
            });
        }, null);
    }

    private static int ToUtf16(string text, int count)
    {
        int offset = 0;
        for (int i = 0; i < count && offset < text.Length; i++)
            offset += char.IsSurrogatePair(text, offset) ? 2 : 1;
        return offset;
    }
    private static int ToCodePoints(string text, int offset)
    {
        int count = 0;
        for (int i = 0; i < offset; count++)
            i += char.IsSurrogatePair(text, i) ? 2 : 1;
        return count;
    }

    public string GetClipboardText() => null;
    public void SetClipboardText(string text) => _ = TrySetClipboardTextAsync(text);
    public Task<bool> TrySetClipboardTextAsync(string text)
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(_ =>
        {
            try { result.TrySetResult(!disposed && Clipboard.Instance.SetData(PlainText, text)); }
            catch (Exception e) { result.TrySetException(e); }
        }, null);
        return result.Task;
    }
    public async Task<string?> TryGetClipboardTextAsync()
    {
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(_ =>
        {
            if (disposed) { result.TrySetResult(null); return; }
            try { Clipboard.Instance.GetData(PlainText, (ok, e) => result.TrySetResult(ok ? e.Data : null)); }
            catch (Exception e) { result.TrySetException(e); }
        }, null);
        try { return await result.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
        catch (TimeoutException) { return null; }
    }

    private void Close()
    {
        View view = (View)field ?? editor;
        lastOnUi = null;
        if (view == null) return;
        InputMethodContext context = Context();
        context.Resized -= OnKeyboardResize;
        context.HideInputPanel();
        context.Deactivate();
        FocusManager.Instance.ClearFocus();
        window.Remove(view);
        view.Dispose();
        field = null;
        editor = null;
        Volatile.Write(ref keyboardHeight, 0);
    }

    // NUI thread. Invalidate pending native edits but keep the engine's current field available
    // for an explicit keyboard reopen after resume.
    public void Suspend() { Interlocked.Increment(ref version); Close(); }

    public void Dispose() { disposed = true; Close(); }
}
