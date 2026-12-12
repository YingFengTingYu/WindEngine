using WindEngine.Platforms.iOS.Input;
using WindEngine.Input;
using WindEngine.Graphics.Rendering;
using WindEngine;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.iOS.Legacy.Input
{
    internal sealed class LegacyTextInput : ITextInputEditHandler, ISoftwareKeyboardHandler, IClipboardHandler
    {
        private readonly IGraphicsDriverHost host;
        private readonly AppleTextInputChanges changes = new();
        public LegacyTextInput(IGraphicsDriverHost host)
        {
            this.host = host;
        }

        private TextInputState state = TextInputState.CreateEmpty();
        private int session;
        private bool publishing;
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
        public void StartTextInput(TextInputState value) => host.InvokeOnRenderThread(() =>
        {
            ++session;
            Enabled = true;
            state = value;
            changes.Reset();
            ApplyState(cancelMarkedText: true);
            NativeMethods.WindLegacy_SetTextFocus(1);
        });

        public void UpdateTextInputState(TextInputState value) => host.InvokeOnRenderThread(() =>
        {
            bool cancel = changes.IsComposing && (!value.IsComposing || value.Text != state.Text) ||
                value.IsSecure != state.IsSecure;
            state = value;
            if (!Enabled || publishing) return;
            if (cancel) changes.Reset();
            ApplyState(cancel);
        });

        public void StopTextInput() => host.InvokeOnRenderThread(() =>
        {
            if (!Enabled) return;
            ++session;
            Enabled = false;
            changes.Reset();
            NativeMethods.WindLegacy_SetTextFocus(0);
        });

        void ISoftwareKeyboardHandler.RequestSoftwareKeyboard(bool fromTouch) => host.InvokeOnRenderThread(() =>
        {
            if (Enabled) NativeMethods.WindLegacy_SetTextFocus(1);
        });

        private void ApplyState(bool cancelMarkedText)
        {
            var caret = state.CaretRectangle;
            NativeMethods.WindLegacy_SetText(state.Text, state.SelectionStart, state.SelectionEnd - state.SelectionStart,
                state.Multiline ? 1 : 0, state.IsSecure ? 1 : 0, cancelMarkedText ? 1 : 0,
                caret.X, caret.Y, caret.Width, caret.Height);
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

        internal int ShouldChange(string text, int start, int length, string replacement, bool marked)
        {
            if (!Enabled) return 0;
            if (replacement != "\n" || state.Multiline && !marked)
            {
                changes.ProposeReplacement(text, start, length, replacement);
                return 1;
            }
            if (marked) return 2; // Confirm the marked text without inserting a line break.

            int current = session;
            TextInput(this, new TextInputReceivedEventArgs('\r'));
            if (Enabled && current == session) StopTextInput();
            return 0;
        }

        internal void Changed(string text, int start, int length, int markedStart, int markedLength)
        {
            if (!Enabled || publishing) return;
            int current = session;
            start = TextInputState.NormalizeUtf16Index(text, start);
            int end = TextInputState.NormalizeUtf16Index(text, start + Math.Clamp(length, 0, text.Length - start));
            bool cancel = false;
            publishing = true;
            try
            {
                if (markedStart >= 0 && markedStart < text.Length && markedLength > 0)
                {
                    int markedEnd = markedStart + Math.Min(markedLength, text.Length - markedStart);
                    TextComposition(this, changes.ObserveMarkedText(state.Text, text, markedStart, text[markedStart..markedEnd], start, end));
                }
                else
                {
                    bool ended = changes.IsComposing;
                    cancel = changes.RemovedMarkedReplacement(state.Text, text);
                    TextInputEdit? edit = cancel ? null : changes.CreateEdit(state.Text, text, start, end);
                    if (cancel) changes.Reset();
                    if (ended) TextComposition(this, new TextCompositionEventArgs(string.Empty, 0, 0));
                    if (current == session && edit is not null &&
                        (edit.Kind != TextInputEditKind.SetSelection || state.SelectionStart != start || state.SelectionEnd != end))
                    {
                        var args = new TextInputEditEventArgs(edit);
                        TextEdit(this, args);
                        if (current == session) state = args.AcceptedState;
                    }
                }
            }
            finally
            {
                publishing = false;
            }
            if (current == session) ApplyState(cancel);
        }
    }
}
