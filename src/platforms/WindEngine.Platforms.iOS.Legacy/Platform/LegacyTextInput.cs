using WindEngine;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.iOS.Legacy
{
    internal sealed class LegacyTextInput : ITextInputEditHandler, IClipboardHandler
    {
        private readonly IGraphicsDriverHost host;
        public LegacyTextInput(IGraphicsDriverHost host)
        {
            this.host = host;
        }

        private TextInputState state = TextInputState.CreateEmpty();
        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight => NativeMethods.WindLegacy_KeyboardHeight();

        public event EventHandler<TextInputReceivedEventArgs> TextInput = delegate
        {
        };
        public event EventHandler<TextCompositionEventArgs> TextComposition = delegate
        {
        };
        public event EventHandler<TextInputEditEventArgs> TextEdit = delegate
        {
        };
        public void StartTextInput(TextInputState value)
        {
            Enabled = true;
            UpdateTextInputState(value);
        }

        public void UpdateTextInputState(TextInputState value)
        {
            state = value;
            this.host.InvokeOnRenderThread(() => NativeMethods.WindLegacy_SetText(state.Text, state.SelectionStart, state.SelectionEnd - state.SelectionStart, Enabled ? 1 : 0, state.Multiline ? 1 : 0));
        }

        public void StopTextInput()
        {
            Enabled = false;
            this.host.InvokeOnRenderThread(() => NativeMethods.WindLegacy_SetText(state.Text, state.SelectionStart, state.SelectionEnd - state.SelectionStart, 0, state.Multiline ? 1 : 0));
        }

        public string GetClipboardText() => this.host.InvokeOnRenderThread(() =>
        {
            nint text = NativeMethods.WindLegacy_CopyClipboardText();
            if (text == 0) return string.Empty;
            try { return Marshal.PtrToStringUTF8(text) ?? string.Empty; }
            finally { NativeMethods.WindLegacy_FreeClipboardText(text); }
        });

        public void SetClipboardText(string text) =>
            this.host.InvokeOnRenderThread(() => NativeMethods.WindLegacy_SetClipboardText(text ?? string.Empty));

        internal void Changed(string text, int start, int length, int markedStart, int markedLength)
        {
            if (!Enabled)
            {
                return;
            }

            if (markedStart >= 0)
            {
                string marked = text.Substring(Math.Clamp(markedStart, 0, text.Length), Math.Min(markedLength, text.Length - Math.Clamp(markedStart, 0, text.Length)));
                TextComposition(this, new TextCompositionEventArgs(marked, Math.Clamp(start - markedStart, 0, marked.Length), length));
                return;
            }

            TextComposition(this, new TextCompositionEventArgs(string.Empty, 0, 0));
            if (!state.Multiline && text.EndsWith('\n'))
            {
                TextInput(this, new TextInputReceivedEventArgs('\r'));
                StopTextInput();
                return;
            }

            TextInputEditEventArgs args = new TextInputEditEventArgs(TextInputEdit.ReplaceRange(0, state.Text.Length, text, start, start + length));
            TextEdit(this, args);
            state = args.AcceptedState;
            if (state.Text != text || state.SelectionStart != start || state.SelectionEnd != start + length)
            {
                UpdateTextInputState(state);
            }
        }
    }
}
