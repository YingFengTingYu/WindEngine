using WindEngine;
using System.Text;

namespace WindEngine.Platforms.Switch
{
    internal sealed unsafe class SwitchTextInputHandler : ITextInputEditHandler, IClipboardHandler
    {
        private TextInputState state;
        private string clipboard = string.Empty;
        private bool pending;
        private bool showing;
        internal Func<bool> UsesHardwareKeyboard { get; set; }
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
            this.state = state;
            Enabled = true;
            pending = UsesHardwareKeyboard?.Invoke() != true;
        }

        public void UpdateTextInputState(TextInputState state)
        {
            this.state = state;
        }

        public void StopTextInput()
        {
            Enabled = false;
            pending = false;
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

        internal bool Pump(bool reopen, Action<bool> setAudioActive = null)
        {
            if (!Enabled || showing || (!pending && !reopen))
            {
                return false;
            }

            pending = false;
            showing = true;
            try
            {
                setAudioActive?.Invoke(false);
                TextInputState before = state;
                byte[] bytes = new byte[0x1000];
                uint result;
                fixed (byte* output = bytes)
                {
                    result = SwitchNative.ShowKeyboard(before.Text, Math.Clamp(before.MaxLength, 1, 500), output, bytes.Length, before.Multiline ? 1 : 0);
                }

                if (result == 0 && Enabled)
                {
                    int length = Array.IndexOf(bytes, (byte)0);
                    string text = TextInputState.TruncateUtf16(Encoding.UTF8.GetString(bytes, 0, length < 0 ? bytes.Length : length), before.MaxLength);
                    TextInputEditEventArgs edit = new(TextInputEdit.ReplaceRange(0, before.Text.Length, text, text.Length, text.Length));
                    TextEdit?.Invoke(this, edit);
                    state = edit.AcceptedState;
                }

                return true;
            }
            finally
            {
                setAudioActive?.Invoke(true);
                showing = false;
            }
        }
    }
}
