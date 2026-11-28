namespace WindEngine.Platforms.SDL
{
    using WindEngine;
    using Silk.NET.Maths;
    using Silk.NET.SDL;
    using System;

    internal sealed class SdlTextInputHandler(Sdl sdl) : ITextInputHandler, IClipboardHandler, IDisposable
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
            sdl.StartTextInput();
            UpdateTextInputState(state);
        }

        public void UpdateTextInputState(TextInputState state)
        {
            TextInputRectangle caret = state?.CaretRectangle ?? default;
            Rectangle<int> inputRect = new(caret.X, caret.Y, Math.Max(1, caret.Width), Math.Max(1, caret.Height));
            sdl.SetTextInputRect(ref inputRect);
        }

        public void StopTextInput()
        {
            if (!Enabled)
            {
                return;
            }

            Enabled = false;
            ClearComposition();
            sdl.StopTextInput();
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

        public string GetClipboardText()
        {
            return disposed ? string.Empty : sdl.GetClipboardTextS();
        }

        public void SetClipboardText(string text)
        {
            if (!disposed)
            {
                sdl.SetClipboardText(text ?? string.Empty);
            }
        }

        public void SetCandidateWindowPosition(int x, int y)
        {
            Rectangle<int> inputRect = new(x, y, 1, 24);
            sdl.SetTextInputRect(ref inputRect);
        }

        public void OnWindowFocusLost()
        {
            ClearComposition();
            if (Enabled)
            {
                sdl.StopTextInput();
            }
        }

        public void OnWindowFocusGained()
        {
            if (Enabled)
            {
                sdl.StartTextInput();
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
