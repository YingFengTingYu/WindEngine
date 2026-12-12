using WindEngine.App;
namespace WindEngine.Platforms.Windows
{
    using WindEngine;
    using WindEngine.UI.Input;
    using System;
    using System.Runtime.InteropServices;

    internal sealed class Win32TextInputHandler : ITextInputHandler, ISoftwareKeyboardHandler, IAsyncClipboardHandler, IDisposable
    {
        private readonly Func<IntPtr> getWindowHandle;
        private readonly AppLoop loop;
        private readonly Win32TouchKeyboard touchKeyboard = new();
        private IntPtr textInputContext;
        private bool contextDisabled;
        private bool touchKeyboardRequested;
        private Utf16TextInput characterInput;
        private int candidateX;
        private int candidateY;
        public Win32TextInputHandler(Func<IntPtr> getWindowHandle, AppLoop loop)
        {
            this.getWindowHandle = getWindowHandle ?? throw new ArgumentNullException(nameof(getWindowHandle));
            this.loop = loop;
        }

        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight => 0;
        public bool IsComposing { get; private set; }

        public event EventHandler<TextInputReceivedEventArgs> TextInput;
        public event EventHandler<TextCompositionEventArgs> TextComposition;
        public void InitializeWindowContext()
        {
            DisableImeContext();
        }

        public void StartTextInput(TextInputState state)
        {
            characterInput.Reset();
            Enabled = true;
            IsComposing = false;
            UpdateTextInputState(state);
            EnableImeContext();
            UpdateCandidateWindow();
        }

        public void UpdateTextInputState(TextInputState state)
        {
            TextInputRectangle caret = state?.CaretRectangle ?? default;
            this.candidateX = Math.Max(0, caret.X);
            this.candidateY = Math.Max(0, caret.Y + caret.Height);
            if (Enabled)
            {
                UpdateCandidateWindow();
            }
        }

        // Ask Windows after the completed tap so its touch release cannot dismiss the pane.
        bool ISoftwareKeyboardHandler.RequestOnTouchRelease => true;

        void ISoftwareKeyboardHandler.RequestSoftwareKeyboard(UiPointerKind pointerKind)
        {
            if (Enabled && pointerKind == UiPointerKind.Touch)
            {
                this.touchKeyboardRequested = true;
                this.touchKeyboard.SetVisible(this.getWindowHandle(), visible: true);
            }
        }

        public void StopTextInput()
        {
            characterInput.Reset();
            Enabled = false;
            IsComposing = false;
            TextComposition?.Invoke(this, new TextCompositionEventArgs(string.Empty, 0, 0));
            DisableImeContext();
            if (this.touchKeyboardRequested)
            {
                // A focus change between editors stops and starts input in the same event.
                this.loop.TryPost(() =>
                {
                    if (!Enabled) HideTouchKeyboard();
                });
            }
        }

        public void OnWindowFocusGained()
        {
            characterInput.Reset();
            IsComposing = false;
            if (Enabled)
            {
                EnableImeContext();
                UpdateCandidateWindow();
            }
        }

        public void OnWindowFocusLost()
        {
            characterInput.Reset();
            IsComposing = false;
            if (Enabled)
            {
                DisableImeContext();
            }
        }

        public bool OnImeComposition(IntPtr lParam)
        {
            if (!Enabled)
            {
                return false;
            }

            long flags = (long)lParam;
            bool hasComposition = (flags & Win32Native.GCS_COMPSTR) != 0;
            bool hasResult = (flags & Win32Native.GCS_RESULTSTR) != 0;
            if (!hasComposition && !hasResult)
            {
                return false;
            }

            IntPtr hwnd = this.getWindowHandle();
            IntPtr context = hwnd == IntPtr.Zero ? IntPtr.Zero : Win32Native.ImmGetContext(hwnd);
            if (context == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                if (hasComposition)
                {
                    string composition = ReadCompositionString(context, Win32Native.GCS_COMPSTR);
                    int cursor = Win32Native.ImmGetCompositionString(context, Win32Native.GCS_CURSORPOS, IntPtr.Zero, 0);
                    TextComposition?.Invoke(this, new TextCompositionEventArgs(composition, Math.Max(0, cursor), 0));
                }

                if (hasResult)
                {
                    TextComposition?.Invoke(this, new TextCompositionEventArgs(string.Empty, 0, 0));
                    string result = ReadCompositionString(context, Win32Native.GCS_RESULTSTR);
                    if (!string.IsNullOrEmpty(result))
                    {
                        OnTextInput(result);
                    }
                }

                return true;
            }
            finally
            {
                Win32Native.ImmReleaseContext(hwnd, context);
            }
        }

        public void OnImeCompositionStarted()
        {
            characterInput.Reset();
            IsComposing = Enabled;
        }

        public void OnImeCompositionEnded()
        {
            characterInput.Reset();
            IsComposing = false;
            TextComposition?.Invoke(this, new TextCompositionEventArgs(string.Empty, 0, 0));
        }

        public void OnTextInput(char character)
        {
            if (char.IsControl(character))
            {
                characterInput.Reset();
                return;
            }

            if (characterInput.Append(character) is { } text) OnTextInput(text);
        }

        public void OnTextInput(string text)
        {
            characterInput.Reset();
            if (!string.IsNullOrEmpty(text))
            {
                TextInput?.Invoke(this, new TextInputReceivedEventArgs(text));
            }
        }

        public string GetClipboardText()
        {
            if (!Win32Native.OpenClipboard(this.getWindowHandle()))
            {
                return string.Empty;
            }

            try
            {
                IntPtr handle = Win32Native.GetClipboardData(Win32Native.CF_UNICODETEXT);
                IntPtr pointer = handle == IntPtr.Zero ? IntPtr.Zero : Win32Native.GlobalLock(handle);
                if (pointer == IntPtr.Zero)
                {
                    return string.Empty;
                }

                try
                {
                    return Marshal.PtrToStringUni(pointer) ?? string.Empty;
                }
                finally
                {
                    Win32Native.GlobalUnlock(handle);
                }
            }
            finally
            {
                Win32Native.CloseClipboard();
            }
        }

        public void SetClipboardText(string text) => TrySetClipboardText(text);

        public Task<bool> TrySetClipboardTextAsync(string text) => Task.FromResult(TrySetClipboardText(text));

        private bool TrySetClipboardText(string text)
        {
            IntPtr window = this.getWindowHandle();
            if (window == IntPtr.Zero)
            {
                return false;
            }

            byte[] bytes = System.Text.Encoding.Unicode.GetBytes((text ?? string.Empty) + '\0');
            IntPtr memory = Win32Native.GlobalAlloc(Win32Native.GMEM_MOVEABLE, (UIntPtr)bytes.Length);
            if (memory == IntPtr.Zero)
            {
                return false;
            }

            bool transferred = false;
            try
            {
                IntPtr pointer = Win32Native.GlobalLock(memory);
                if (pointer == IntPtr.Zero)
                {
                    return false;
                }

                try
                {
                    Marshal.Copy(bytes, 0, pointer, bytes.Length);
                }
                finally
                {
                    Win32Native.GlobalUnlock(memory);
                }

                if (!Win32Native.OpenClipboard(window))
                {
                    return false;
                }

                try
                {
                    transferred = Win32Native.EmptyClipboard() &&
                        Win32Native.SetClipboardData(Win32Native.CF_UNICODETEXT, memory) != IntPtr.Zero;
                    return transferred;
                }
                finally
                {
                    Win32Native.CloseClipboard();
                }
            }
            finally
            {
                if (!transferred)
                {
                    Win32Native.GlobalFree(memory);
                }
            }
        }

        public void Dispose()
        {
            HideTouchKeyboard();
            EnableImeContext();
        }

        private void HideTouchKeyboard()
        {
            if (!this.touchKeyboardRequested) return;

            this.touchKeyboardRequested = false;
            this.touchKeyboard.SetVisible(this.getWindowHandle(), visible: false);
        }

        private void EnableImeContext()
        {
            IntPtr hwnd = this.getWindowHandle();
            if (hwnd == IntPtr.Zero || !this.contextDisabled)
            {
                return;
            }

            Win32Native.ImmAssociateContext(hwnd, this.textInputContext);
            this.contextDisabled = false;
        }

        private void DisableImeContext()
        {
            IntPtr hwnd = this.getWindowHandle();
            if (hwnd == IntPtr.Zero || this.contextDisabled)
            {
                return;
            }

            IntPtr previousContext = Win32Native.ImmAssociateContext(hwnd, IntPtr.Zero);
            if (previousContext != IntPtr.Zero)
            {
                this.textInputContext = previousContext;
            }

            this.contextDisabled = true;
        }

        private void UpdateCandidateWindow()
        {
            IntPtr hwnd = this.getWindowHandle();
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            IntPtr context = Win32Native.ImmGetContext(hwnd);
            if (context == IntPtr.Zero)
            {
                return;
            }

            try
            {
                Win32Native.CANDIDATEFORM candidateForm = new()
                {
                    dwStyle = Win32Native.CFS_CANDIDATEPOS,
                    ptCurrentPos = new Win32Native.POINT
                    {
                        x = this.candidateX,
                        y = this.candidateY
                    }
                };
                Win32Native.ImmSetCandidateWindow(context, ref candidateForm);
                Win32Native.COMPOSITIONFORM compositionForm = new()
                {
                    dwStyle = Win32Native.CFS_POINT,
                    ptCurrentPos = new Win32Native.POINT
                    {
                        x = this.candidateX,
                        y = this.candidateY
                    }
                };
                Win32Native.ImmSetCompositionWindow(context, ref compositionForm);
                Win32Native.SetCaretPos(this.candidateX, this.candidateY);
            }
            finally
            {
                Win32Native.ImmReleaseContext(hwnd, context);
            }
        }

        private static string ReadCompositionString(IntPtr context, uint index)
        {
            int byteCount = Win32Native.ImmGetCompositionString(context, index, IntPtr.Zero, 0);
            if (byteCount <= 0)
            {
                return string.Empty;
            }

            IntPtr buffer = Marshal.AllocHGlobal(byteCount);
            try
            {
                int copiedByteCount = Win32Native.ImmGetCompositionString(context, index, buffer, (uint)byteCount);
                return copiedByteCount <= 0 ? string.Empty : Marshal.PtrToStringUni(buffer, copiedByteCount / sizeof(char)) ?? string.Empty;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }
}
