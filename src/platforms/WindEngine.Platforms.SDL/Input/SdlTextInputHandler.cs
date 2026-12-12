using WindEngine.Input;
namespace WindEngine.Platforms.SDL.Input
{
    using WindEngine;
    using System;
    using System.Runtime.InteropServices;

    internal sealed class SdlTextInputHandler : ITextInputHandler, IClipboardHandler, IDisposable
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
            if (windowFocused) StartNativeTextInput();
        }

        public void UpdateTextInputState(TextInputState state)
        {
            bool composing = state?.IsComposing == true;
            bool cancelled = IsComposing && editorIsComposing && !composing;
            caret = state?.CaretRectangle ?? default;
            editorIsComposing = composing;
            if (!NativeInputActive) return;

            if (cancelled)
            {
                // Restarting resets the native composition on X11, Wayland and Cocoa too.
                IsComposing = false;
                StopNativeTextInput();
                StartNativeTextInput();
            }
            else UpdateNativeInputRect();
        }

        internal void SetWindowSize(int width, int height, int drawableWidth, int drawableHeight)
        {
            // The SDL Win32 backend passes the rectangle directly to IMM in
            // client pixels. Cocoa and Wayland use their window units instead.
            if (OperatingSystem.IsWindows() || width <= 0 || height <= 0) return;
            double scaleX = (double)drawableWidth / width;
            double scaleY = (double)drawableHeight / height;
            if (scaleX == pixelsPerUnitX && scaleY == pixelsPerUnitY) return;
            pixelsPerUnitX = scaleX;
            pixelsPerUnitY = scaleY;
            if (NativeInputActive) UpdateNativeInputRect();
        }

        public void StopTextInput()
        {
            if (!Enabled)
            {
                return;
            }

            Enabled = false;
            editorIsComposing = false;
            if (windowFocused) StopNativeTextInput();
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
                TextComposition?.Invoke(this, CreateComposition(text, selectionStart, selectionLength, OperatingSystem.IsLinux()));
            }
        }

        internal unsafe void OnExtendedTextComposition(SdlTextEditingExtEvent editing)
        {
            string text;
            try
            {
                if (!NativeInputActive) return;
                text = Marshal.PtrToStringUTF8((nint)editing.Text) ?? string.Empty;
            }
            finally
            {
                SdlNative.Free(editing.Text);
            }

            OnTextComposition(text, editing.Start, editing.Length);
        }

        internal static TextCompositionEventArgs CreateComposition(string text, int start, int length, bool scalarOffsets)
        {
            if (start < 0) return new(text, text.Length, 0);

            // SDL's Linux backends count Unicode scalars, while Win32 and Cocoa use UTF-16.
            int end = (int)Math.Min((long)start + Math.Max(0, length), text.Length);
            if (scalarOffsets)
            {
                start = Utf16Index(text, start);
                end = Utf16Index(text, end);
            }
            return new(text, start, Math.Max(0, end - start));
        }

        private static int Utf16Index(string text, int scalars)
        {
            int index = 0;
            while (scalars-- > 0 && index < text.Length)
                index += char.IsSurrogatePair(text, index) ? 2 : 1;
            return index;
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

        private void StartNativeTextInput()
        {
            UpdateNativeInputRect();
            SdlNative.StartTextInput();
            // Cocoa and Win32 attach their native editor/context at StartTextInput.
            if (!OperatingSystem.IsLinux()) UpdateNativeInputRect();
        }

        private static unsafe void StopNativeTextInput()
        {
            SdlNative.StopTextInput();
            // SDL stops and drains the ordinary text event types. Extended
            // events are separate and still own an SDL-allocated string.
            SdlEvent pending = default;
            while (SdlNative.PeepEvents(ref pending, 1, SdlEventAction.Get, SdlEventType.TextEditingExt, SdlEventType.TextEditingExt) > 0)
                SdlNative.Free(pending.EditExt.Text);
        }

        private void UpdateNativeInputRect()
        {
            SdlRect inputRect = ToWindowRect(caret, pixelsPerUnitX, pixelsPerUnitY);
            SdlNative.SetTextInputRect(in inputRect);
        }

        internal static SdlRect ToWindowRect(TextInputRectangle rect, double scaleX, double scaleY)
        {
            int left = (int)Math.Floor(rect.X / scaleX);
            int top = (int)Math.Floor(rect.Y / scaleY);
            int right = (int)Math.Ceiling(((double)rect.X + rect.Width) / scaleX);
            int bottom = (int)Math.Ceiling(((double)rect.Y + rect.Height) / scaleY);
            return new(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
        }

        public void OnWindowFocusLost()
        {
            if (NativeInputActive) StopNativeTextInput();
            windowFocused = false;
            editorIsComposing = false;
            ClearComposition();
        }

        public void OnWindowFocusGained()
        {
            if (windowFocused) return;
            windowFocused = true;
            if (Enabled) StartNativeTextInput();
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
