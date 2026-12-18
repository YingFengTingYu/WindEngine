using SDL;
using static SDL.SDL3;
using WindEngine.Input;
namespace WindEngine.Hosts.SDL3.Input
{
    using WindEngine;
    using System;
    using System.Runtime.InteropServices;

    internal sealed unsafe class SdlTextInputHandler(SDL_Window* window) : ITextInputHandler, IClipboardHandler, IDisposable
    {
        private bool disposed;
        private bool windowFocused;
        private bool editorIsComposing;
        private TextInputRectangle caret;
        private double pixelsPerUnitX = 1;
        private double pixelsPerUnitY = 1;
        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight => 0;
        public bool IsComposing { get; private set; }
        private bool NativeInputActive => Enabled && windowFocused;

        public event EventHandler<TextInputReceivedEventArgs> TextInput;
        public event EventHandler<TextCompositionEventArgs> TextComposition;
        public void StartTextInput(TextInputState state)
        {
            if (disposed || Enabled)
            {
                return;
            }

            Enabled = true;
            caret = state?.CaretRectangle ?? default;
            if (windowFocused)
            {
                StartNativeTextInput();
            }
        }

        public void UpdateTextInputState(TextInputState state)
        {
            bool composing = state?.IsComposing == true;
            bool cancelled = IsComposing && editorIsComposing && !composing;
            caret = state?.CaretRectangle ?? default;
            editorIsComposing = composing;
            if (!NativeInputActive)
            {
                return;
            }

            if (cancelled)
            {
                // Restarting resets the native composition on X11, Wayland and Cocoa too.
                IsComposing = false;
                StopNativeTextInput();
                StartNativeTextInput();
            }
            else
            {
                UpdateNativeInputRect();
            }
        }

        internal void SetWindowSize(int width, int height, int drawableWidth, int drawableHeight)
        {
            if (width <= 0 || height <= 0)
            {
                return;
            }

            double scaleX = (double)drawableWidth / width;
            double scaleY = (double)drawableHeight / height;
            if (scaleX == pixelsPerUnitX && scaleY == pixelsPerUnitY)
            {
                return;
            }

            pixelsPerUnitX = scaleX;
            pixelsPerUnitY = scaleY;
            if (NativeInputActive)
            {
                UpdateNativeInputRect();
            }
        }

        public void StopTextInput()
        {
            if (!Enabled)
            {
                return;
            }

            Enabled = false;
            editorIsComposing = false;
            if (windowFocused)
            {
                StopNativeTextInput();
            }

            ClearComposition();
        }

        public void OnTextInput(string text)
        {
            if (NativeInputActive && !string.IsNullOrEmpty(text))
            {
                ClearComposition();
                TextInput?.Invoke(this, new TextInputReceivedEventArgs(text));
            }
        }

        public void OnTextComposition(string text, int selectionStart, int selectionLength)
        {
            if (NativeInputActive)
            {
                if (text.Length == 0)
                {
                    ClearComposition();
                    return;
                }

                IsComposing = true;
                TextComposition?.Invoke(this, CreateComposition(text, selectionStart, selectionLength));
            }
        }

        internal static TextCompositionEventArgs CreateComposition(string text, int start, int length)
        {
            if (start < 0)
            {
                return new(text, text.Length, 0);
            }

            // SDL3 offsets count Unicode characters. The editor indexes UTF-16 code units.
            int end = (int)Math.Min((long)start + Math.Max(0, length), text.Length);
            start = Utf16Index(text, start);
            end = Utf16Index(text, end);
            return new(text, start, Math.Max(0, end - start));
        }

        private static int Utf16Index(string text, int scalars)
        {
            int index = 0;
            while (scalars-- > 0 && index < text.Length)
            {
                index += char.IsSurrogatePair(text, index) ? 2 : 1;
            }

            return index;
        }

        public unsafe string GetClipboardText()
        {
            if (disposed)
            {
                return string.Empty;
            }

            byte* text = Unsafe_SDL_GetClipboardText();
            try
            {
                return Marshal.PtrToStringUTF8((nint)text) ?? string.Empty;
            }
            finally
            {
                SDL_free(text);
            }
        }

        public void SetClipboardText(string text)
        {
            if (!disposed)
            {
                SDL_SetClipboardText(text ?? string.Empty);
            }
        }

        private void StartNativeTextInput()
        {
            UpdateNativeInputRect();
            SDL_StartTextInput(window);
            UpdateNativeInputRect();
        }

        private void StopNativeTextInput() => SDL_StopTextInput(window);

        private void UpdateNativeInputRect()
        {
            SDL_Rect inputRect = ToWindowRect(caret, pixelsPerUnitX, pixelsPerUnitY);
            SDL_SetTextInputArea(window, &inputRect, 0);
        }

        internal static SDL_Rect ToWindowRect(TextInputRectangle rect, double scaleX, double scaleY)
        {
            int left = (int)Math.Floor(rect.X / scaleX);
            int top = (int)Math.Floor(rect.Y / scaleY);
            int right = (int)Math.Ceiling(((double)rect.X + rect.Width) / scaleX);
            int bottom = (int)Math.Ceiling(((double)rect.Y + rect.Height) / scaleY);
            return new() { x = left, y = top, w = Math.Max(1, right - left), h = Math.Max(1, bottom - top) };
        }

        public void OnWindowFocusLost()
        {
            if (NativeInputActive)
            {
                StopNativeTextInput();
            }

            windowFocused = false;
            editorIsComposing = false;
            ClearComposition();
        }

        public void OnWindowFocusGained()
        {
            if (windowFocused)
            {
                return;
            }

            windowFocused = true;
            if (Enabled)
            {
                StartNativeTextInput();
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
