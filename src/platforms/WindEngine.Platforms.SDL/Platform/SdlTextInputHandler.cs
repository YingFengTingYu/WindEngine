namespace WindEngine.Platforms.SDL
{
    using WindEngine;
    using System;
    using System.Runtime.InteropServices;

    internal sealed class SdlTextInputHandler : ITextInputHandler, IClipboardHandler, IDisposable
    {
        private bool disposed;
        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight => 0;
        public bool IsComposing { get; private set; }

        public event EventHandler<TextInputReceivedEventArgs> TextInput;
        public event EventHandler<TextCompositionEventArgs> TextComposition;
        public void StartTextInput(TextInputState state)
        {
            if (disposed || Enabled)
            {
                return;
            }

            Enabled = true;
            SdlNative.StartTextInput();
            UpdateTextInputState(state);
        }

        public void UpdateTextInputState(TextInputState state)
        {
            TextInputRectangle caret = state?.CaretRectangle ?? default;
            SdlRect inputRect = new(caret.X, caret.Y, Math.Max(1, caret.Width), Math.Max(1, caret.Height));
            SdlNative.SetTextInputRect(in inputRect);
        }

        public void StopTextInput()
        {
            if (!Enabled)
            {
                return;
            }

            Enabled = false;
            ClearComposition();
            SdlNative.StopTextInput();
        }

        public void OnTextInput(string text)
        {
            if (!disposed && !string.IsNullOrEmpty(text))
            {
                ClearComposition();
                TextInput?.Invoke(this, new TextInputReceivedEventArgs(text));
            }
        }

        public void OnTextComposition(string text, int selectionStart, int selectionLength)
        {
            if (!disposed && Enabled)
            {
                IsComposing = !string.IsNullOrEmpty(text);
                TextComposition?.Invoke(this, new TextCompositionEventArgs(text, selectionStart, selectionLength));
            }
        }

        public unsafe string GetClipboardText()
        {
            if (disposed)
            {
                return string.Empty;
            }

            byte* text = SdlNative.GetClipboardText();
            try
            {
                return Marshal.PtrToStringUTF8((nint)text) ?? string.Empty;
            }
            finally
            {
                SdlNative.Free(text);
            }
        }

        public void SetClipboardText(string text)
        {
            if (!disposed)
            {
                SdlNative.SetClipboardText(text ?? string.Empty);
            }
        }

        public void SetCandidateWindowPosition(int x, int y)
        {
            SdlRect inputRect = new(x, y, 1, 24);
            SdlNative.SetTextInputRect(in inputRect);
        }

        public void OnWindowFocusLost()
        {
            ClearComposition();
            if (Enabled)
            {
                SdlNative.StopTextInput();
            }
        }

        public void OnWindowFocusGained()
        {
            if (Enabled)
            {
                SdlNative.StartTextInput();
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            StopTextInput();
            disposed = true;
            TextInput = null;
        }

        private void ClearComposition()
        {
            if (IsComposing)
            {
                IsComposing = false;
                TextComposition?.Invoke(this, new TextCompositionEventArgs(string.Empty, 0, 0));
            }
        }
    }
}
