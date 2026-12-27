using WindEngine.Input;
using WindEngine;

namespace WindEngine.Platforms.BilibiliToy
{
    internal sealed class BrowserTextInputHandler : ITextInputEditHandler, IAsyncClipboardHandler, IAsyncClipboardReader
    {
        private readonly Action<bool, TextInputState> setTextInputEnabled;
        private readonly Action<string> setClipboardText;
        private readonly Func<string, Task<bool>> writeClipboardAsync;
        private readonly Func<Task<string>> readClipboardAsync;
        private long nextClipboardVersion;
        private long appliedClipboardVersion;
        private int sessionVersion;
        private string clipboardText = string.Empty;
        private TextInputState state = TextInputState.CreateEmpty();
        public BrowserTextInputHandler(Action<bool, TextInputState> setTextInputEnabled, Action<string> setClipboardText,
            Func<string, Task<bool>> writeClipboardAsync, Func<Task<string>> readClipboardAsync = null)
        {
            this.setTextInputEnabled = setTextInputEnabled ?? throw new ArgumentNullException(nameof(setTextInputEnabled));
            this.setClipboardText = setClipboardText ?? throw new ArgumentNullException(nameof(setClipboardText));
            this.readClipboardAsync = readClipboardAsync;
            this.writeClipboardAsync = writeClipboardAsync ?? throw new ArgumentNullException(nameof(writeClipboardAsync));
        }

        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight { get; internal set; }
        internal int EditingRevision { get; private set; }
        internal TextInputState State => state;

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
            sessionVersion++;
            EditingRevision++;
            setTextInputEnabled(true, state);
        }

        public void UpdateTextInputState(TextInputState inputState)
        {
            if (!Enabled)
            {
                return;
            }

            StoreState(inputState ?? TextInputState.CreateEmpty());
            setTextInputEnabled(true, state);
        }

        public void StopTextInput()
        {
            if (!Enabled)
            {
                return;
            }

            Enabled = false;
            VirtualKeyboardHeight = 0;
            sessionVersion++;
            EditingRevision++;
            state = TextInputState.CreateEmpty();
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

            int session = sessionVersion;
            TextInputEditEventArgs args = new(edit);
            TextEdit?.Invoke(this, args);
            if (session == sessionVersion) StoreState(args.AcceptedState);
            return state;
        }

        private void StoreState(TextInputState next)
        {
            if (state.Text != next.Text || state.SelectionAnchor != next.SelectionAnchor ||
                state.SelectionCaret != next.SelectionCaret || state.Multiline != next.Multiline ||
                state.IsSecure != next.IsSecure || state.Options != next.Options || state.MaxLength != next.MaxLength)
            {
                EditingRevision++;
            }
            state = next;
        }

        public void DispatchTextComposition(string text, int selectionStart, int selectionLength, (int Start, int End)? replacementRange = null)
        {
            if (Enabled)
            {
                EditingRevision++;
                TextComposition?.Invoke(this, new TextCompositionEventArgs(text, selectionStart, selectionLength)
                {
                    ReplacementRange = replacementRange,
                });
            }
        }

        public string GetClipboardText()
        {
            return clipboardText;
        }

        public Task<string?> TryGetClipboardTextAsync() => readClipboardAsync?.Invoke() ?? Task.FromResult(clipboardText);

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
