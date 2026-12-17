using WindEngine.Input;

namespace WindEngine.Platforms.Vita;

// The native editor owns composition and hands us one UTF-16 replacement on Enter.
internal sealed unsafe class VitaTextInput : ITextInputEditHandler, ISoftwareKeyboardHandler, IClipboardHandler
{
    private const int Capacity = 2048;
    private TextInputState state;
    private bool pending;
    private int session;
    private string clipboard = string.Empty;
    public bool Enabled => state != null;
    public int VirtualKeyboardHeight => 0;
    bool ISoftwareKeyboardHandler.RequestOnTouchRelease => true;
    public event EventHandler<TextInputEditEventArgs> TextEdit;
    // SceImeDialog does not emit per-character or preedit events.
    public event EventHandler<TextInputReceivedEventArgs> TextInput;
    internal Func<bool> HasKeyboard { get; set; }
    internal void Receive(string value)
    {
        if (!Enabled) return;
        pending = false;
        TextInput?.Invoke(this, new TextInputReceivedEventArgs(value));
    }
    public event EventHandler<TextCompositionEventArgs> TextComposition { add { } remove { } }

    public void StartTextInput(TextInputState value)
    {
        state = value;
        pending = HasKeyboard?.Invoke() != true;
        session++;
    }

    public void UpdateTextInputState(TextInputState value) => state = value;
    public void StopTextInput()
    {
        state = null;
        pending = false;
        session++;
    }
    void ISoftwareKeyboardHandler.RequestSoftwareKeyboard(bool fromTouch) => pending = Enabled;
    public string GetClipboardText() => clipboard;
    public void SetClipboardText(string text) => clipboard = text ?? string.Empty;

    internal bool Pump(Action present, Func<bool> poll)
    {
        if (!pending || !Enabled) return false;
        pending = false;
        var before = state;
        int owner = session;
        int limit = Math.Min(before.MaxLength, Capacity);
        if (limit <= 0 || before.Text.Length > limit || before.Text.Contains('\0')) return false;
        Span<char> buffer = stackalloc char[Capacity + 1];
        buffer.Clear();
        fixed (char* title = "Input", initial = before.Text, output = buffer)
        {
            SceImeDialogParam p;
            sceImeDialogParamInit(&p);
            p.title = (ushort*)title;
            p.initialText = (ushort*)initial;
            p.inputTextBuffer = (ushort*)output;
            p.maxTextLength = (uint)limit;
            p.dialogMode = (uint)SceImeDialogDialogMode.SCE_IME_DIALOG_DIALOG_MODE_WITH_CANCEL;
            if (before.Multiline) p.option |= (uint)SceImeOption.SCE_IME_OPTION_MULTILINE;
            if (before.IsSecure) p.textBoxMode = (uint)SceImeDialogTextboxMode.SCE_IME_DIALOG_TEXTBOX_MODE_PASSWORD;
            int rc = sceImeDialogInit(&p);
            if (rc < 0)
            {
                Console.Error.WriteLine($"sceImeDialogInit failed (0x{rc:x8})");
                return false;
            }
            try
            {
                while (sceImeDialogGetStatus() == SceCommonDialogStatus.SCE_COMMON_DIALOG_STATUS_RUNNING)
                {
                    if (owner != session || !poll()) return true;
                    present();
                }
                SceImeDialogResult result;
                if (sceImeDialogGetStatus() != SceCommonDialogStatus.SCE_COMMON_DIALOG_STATUS_FINISHED ||
                    sceImeDialogGetResult(&result) < 0 || result.result != (int)SceCommonDialogResult.SCE_COMMON_DIALOG_RESULT_OK ||
                    result.button != (int)SceImeDialogButton.SCE_IME_DIALOG_BUTTON_ENTER ||
                    owner != session || state.Text != before.Text || before.IsSecure != state.IsSecure ||
                    state.Multiline != before.Multiline || state.MaxLength <= 0) return true;
                int end = buffer.IndexOf('\0');
                if (end < 0 || end > limit) return true;
                string text = TextInputState.TruncateUtf16(new string(buffer[..end]), Math.Min(state.MaxLength, limit));
                if (text != before.Text && (text.Length > 0 || end == 0) && TextEdit is { } publish)
                {
                    var edit = new TextInputEditEventArgs(TextInputEdit.ReplaceRange(0, before.Text.Length, text, text.Length, text.Length));
                    publish(this, edit);
                    if (owner == session) state = edit.AcceptedState;
                }
                return true;
            }
            finally
            {
                if (sceImeDialogGetStatus() == SceCommonDialogStatus.SCE_COMMON_DIALOG_STATUS_RUNNING) sceImeDialogAbort();
                sceImeDialogTerm();
                buffer.Clear();
            }
        }
    }
}
