using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using WindEngine.Input;

namespace WindEngine.Platforms.Windows.Legacy
{
    // WinForms supplies committed UTF-16 characters. Editing shortcuts stay
    // on the ordered keyboard path so Ctrl+A, Backspace and Enter fire once.
    internal sealed class WindowTextInput : ITextInputHandler, IAsyncClipboardHandler
    {
        private Utf16TextInput decoder;
        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight => 0;
        public event EventHandler<TextInputReceivedEventArgs> TextInput;
        // No preedit was started, so there is no composition to end on blur.
        // A synthetic cancellation here would re-enter focus selection mid-transfer.
        public event EventHandler<TextCompositionEventArgs> TextComposition { add { } remove { } }

        public void StartTextInput(TextInputState state)
        {
            decoder.Reset();
            Enabled = true;
        }

        public void UpdateTextInputState(TextInputState state) { }

        public void StopTextInput()
        {
            Enabled = false;
            Reset();
        }

        internal void Reset() => decoder.Reset();

        internal void Commit(char character)
        {
            if (!Enabled || char.IsControl(character)) { decoder.Reset(); return; }
            string text = decoder.Append(character);
            if (text != null) TextInput?.Invoke(this, new TextInputReceivedEventArgs(text));
        }

        public string GetClipboardText()
        {
            try { return Clipboard.GetText(TextDataFormat.UnicodeText); }
            catch (ExternalException) { return string.Empty; }
        }

        public void SetClipboardText(string text) => TrySetClipboardTextAsync(text);

        public Task<bool> TrySetClipboardTextAsync(string text)
        {
            if (string.IsNullOrEmpty(text)) return Task.FromResult(false);
            try
            {
                Clipboard.SetText(text, TextDataFormat.UnicodeText);
                return Task.FromResult(true);
            }
            catch (ExternalException) { return Task.FromResult(false); }
        }
    }
}
