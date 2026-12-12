using WindEngine;
using WindEngine.UI.Input;

namespace WindEngine.Platforms.Switch
{
    internal sealed class SwitchTextInputHandler(Func<string, int, bool, bool, string> showKeyboard = null)
        : ITextInputEditHandler, ISoftwareKeyboardHandler, IClipboardHandler
    {
        // libnx reserves 0x1f4 bytes for the initial UTF-16 text, including its terminator.
        private const int MaxKeyboardLength = 0x1f4 / sizeof(char) - 1;
        private readonly Func<string, int, bool, bool, string> showKeyboard = showKeyboard ?? SwitchNative.ShowKeyboard;
        private TextInputState state;
        private string clipboard = string.Empty;
        private bool pending;
        private bool showing;
        private int inputSession;
        internal Func<bool> ShouldOpenOnFocus { get; set; }
        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight => 0; // swkbd is a separate full-screen applet.

        public event EventHandler<TextInputEditEventArgs> TextEdit;
        public event EventHandler<TextInputReceivedEventArgs> TextInput;
        public event EventHandler<TextCompositionEventArgs> TextComposition
        {
            add
            {
            }

            remove
            {
            }
        }

        public void StartTextInput(TextInputState state)
        {
            inputSession++;
            this.state = state;
            Enabled = true;
            pending = ShouldOpenOnFocus?.Invoke() != false;
        }

        public void UpdateTextInputState(TextInputState state)
        {
            this.state = state;
        }

        public void StopTextInput()
        {
            inputSession++;
            Enabled = false;
            pending = false;
        }

        bool ISoftwareKeyboardHandler.RequestOnTouchRelease => true;

        void ISoftwareKeyboardHandler.RequestSoftwareKeyboard(UiPointerKind pointerKind)
        {
            if (Enabled && pointerKind == UiPointerKind.Touch) pending = true;
        }

        public string GetClipboardText() => clipboard;
        public void SetClipboardText(string text) => clipboard = text ?? string.Empty;
        internal void ReceiveHardwareText(string text)
        {
            if (Enabled && !showing && text.Length != 0)
            {
                pending = false;
                TextInput?.Invoke(this, new TextInputReceivedEventArgs(text));
            }
        }

        internal bool Pump(bool reopen, Action<bool> setActive = null)
        {
            if (!Enabled || showing || (!pending && !reopen))
            {
                return false;
            }

            pending = false;
            if (!CanPrefill(state)) return false;

            int session = inputSession;
            showing = true;
            try
            {
                setActive?.Invoke(false);
                if (session != inputSession || !CanPrefill(state)) return false;

                TextInputState before = state;
                int limit = Math.Min(before.MaxLength, MaxKeyboardLength);
                string draft = showKeyboard(before.Text, limit, before.Multiline, before.IsSecure);
                if (draft == null || session != inputSession || state.Text != before.Text || state.IsSecure != before.IsSecure ||
                    state.Multiline != before.Multiline || state.MaxLength == 0)
                    return true;

                string text = TextInputState.TruncateUtf16(draft, Math.Min(limit, state.MaxLength));
                if (text != before.Text && (text.Length > 0 || draft.Length == 0) && TextEdit is { } publish)
                {
                    TextInputEditEventArgs edit = new(TextInputEdit.ReplaceRange(0, before.Text.Length, text, text.Length, text.Length));
                    publish(this, edit);
                    if (session == inputSession) state = edit.AcceptedState;
                }

                return true;
            }
            finally
            {
                try { setActive?.Invoke(true); }
                finally { showing = false; }
            }
        }

        // A truncated prefill, including one cut off by an embedded NUL,
        // could replace unseen original text on confirmation.
        private static bool CanPrefill(TextInputState state) =>
            state.MaxLength > 0 && state.Text.Length <= Math.Min(state.MaxLength, MaxKeyboardLength) && !state.Text.Contains('\0');
    }
}
