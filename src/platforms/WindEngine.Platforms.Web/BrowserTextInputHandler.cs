using WindEngine;

namespace WindEngine.Platforms.Web
{
    internal sealed class BrowserTextInputHandler : ITextInputEditHandler, IAsyncClipboardHandler
    {
        private readonly Action<bool, TextInputState> setTextInputEnabled;
        private readonly Action<string> setClipboardText;
        private readonly Func<string, Task<bool>> writeClipboardAsync;
        private long nextClipboardVersion;
        private long appliedClipboardVersion;
        private string clipboardText = string.Empty;
        private TextInputState state = TextInputState.CreateEmpty();
        public BrowserTextInputHandler(Action<bool, TextInputState> setTextInputEnabled, Action<string> setClipboardText,
            Func<string, Task<bool>> writeClipboardAsync)
        {
            this.setTextInputEnabled = setTextInputEnabled ?? throw new ArgumentNullException(nameof(setTextInputEnabled));
            this.setClipboardText = setClipboardText ?? throw new ArgumentNullException(nameof(setClipboardText));
            this.writeClipboardAsync = writeClipboardAsync ?? throw new ArgumentNullException(nameof(writeClipboardAsync));
        }

        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight => 0;

        public event EventHandler<TextInputReceivedEventArgs>? TextInput;
        public event EventHandler<TextCompositionEventArgs>? TextComposition;
        public event EventHandler<TextInputEditEventArgs>? TextEdit;
        public void StartTextInput(TextInputState inputState)
        {
            if (Enabled)
            {
                return;
            }

            state = inputState ?? TextInputState.CreateEmpty();
            Enabled = true;
            setTextInputEnabled(true, state);
        }

        public void UpdateTextInputState(TextInputState inputState)
        {
            if (!Enabled)
            {
                return;
            }

            state = inputState ?? TextInputState.CreateEmpty();
            setTextInputEnabled(true, state);
        }

        public void StopTextInput()
        {
            if (!Enabled)
            {
                return;
            }

            Enabled = false;
            setTextInputEnabled(false, state);
        }

        public void OnTextInput(string text)
        {
            if (!string.IsNullOrEmpty(text))
            {
                TextInput?.Invoke(this, new TextInputReceivedEventArgs(text));
            }
        }

        public TextInputState DispatchTextEdit(TextInputEdit edit)
        {
            if (!Enabled)
            {
                return state;
            }

            TextInputEditEventArgs args = new(edit);
            TextEdit?.Invoke(this, args);
            state = args.AcceptedState;
            return state;
        }

        public void DispatchTextComposition(string text, int selectionStart, int selectionLength)
        {
            if (Enabled)
            {
                TextComposition?.Invoke(this, new TextCompositionEventArgs(text, selectionStart, selectionLength));
            }
        }

        public string GetClipboardText()
        {
            return clipboardText;
        }

        public void SetClipboardText(string text)
        {
            UpdateClipboardText(text);
            setClipboardText(clipboardText);
        }

        public async Task<bool> TrySetClipboardTextAsync(string text)
        {
            long version = ++nextClipboardVersion;
            text ??= string.Empty;
            if (!await writeClipboardAsync(text)) return false;
            if (version > appliedClipboardVersion)
            {
                clipboardText = text;
                appliedClipboardVersion = version;
            }
            return true;
        }

        public void UpdateClipboardText(string text)
        {
            appliedClipboardVersion = ++nextClipboardVersion;
            clipboardText = text ?? string.Empty;
        }
    }
}
