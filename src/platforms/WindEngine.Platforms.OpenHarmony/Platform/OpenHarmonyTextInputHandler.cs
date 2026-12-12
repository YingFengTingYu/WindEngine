namespace WindEngine.Platforms.OpenHarmony
{
    using WindEngine.UI.Input;

    internal sealed class OpenHarmonyTextInputHandler : ITextInputEditHandler, ISoftwareKeyboardHandler, IAsyncClipboardHandler, IDisposable
    {
        private readonly OpenHarmonyHost app;
        private OpenHarmonyInputMethod inputMethod;
        private int inputSession;
        private (int Left, int Top) drawableOrigin;
        private int keyboardHeight;
        private readonly Lock stateLock = new();
        private TextInputState state = TextInputState.CreateEmpty();
        private bool applyingNativeCallback;
        private volatile bool nativePreviewActive;
        public OpenHarmonyTextInputHandler(OpenHarmonyHost app)
        {
            this.app = app ?? throw new ArgumentNullException(nameof(app));
        }

        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight => Math.Clamp(keyboardHeight, 0, app.BackBufferHeight);
        internal bool IsComposing => nativePreviewActive;

        public event EventHandler<TextInputReceivedEventArgs> TextInput;
        public event EventHandler<TextCompositionEventArgs> TextComposition;
        public event EventHandler<TextInputEditEventArgs> TextEdit;
        public void StartTextInput(TextInputState state)
        {
            SetState(state);
            nativePreviewActive = false;
            if (Enabled)
            {
                inputMethod?.RefreshTextState();
                return;
            }

            Enabled = true;
            int session = ++inputSession;
            _ = app.SetTextInputEnabled(true);
            // Detaching can queue native callbacks on the UI thread. Let them run
            // before opening a new input connection for the next focused editor.
            app.PostToRenderThread(() => Attach(session, retryDetached: true));
        }

        private void Attach(int session, bool retryDetached)
        {
            if (!Enabled || inputSession != session)
            {
                return;
            }

            inputMethod = new OpenHarmonyInputMethod(app);
            if (inputMethod.Attach())
            {
                if (inputMethod.RefreshTextState() != InputMethod_ErrorCode.IME_ERR_DETACHED)
                {
                    return;
                }

                if (retryDetached)
                {
                    ReleaseInputMethod();
                    app.PostToRenderThread(() => Attach(session, retryDetached: false));
                    return;
                }
            }

            StopTextInput();
        }

        void ISoftwareKeyboardHandler.RequestSoftwareKeyboard(UiPointerKind pointerKind)
        {
            if (inputMethod?.ReopenKeyboard() == InputMethod_ErrorCode.IME_ERR_DETACHED)
            {
                ReleaseInputMethod();
                int session = inputSession;
                app.PostToRenderThread(() => Attach(session, retryDetached: true));
            }
        }

        public void UpdateTextInputState(TextInputState state)
        {
            if (state?.IsSecure == true)
            {
                nativePreviewActive = false;
            }

            SetState(state);
            if (!applyingNativeCallback)
            {
                inputMethod?.RefreshTextState();
            }
        }

        public void StopTextInput()
        {
            if (!Enabled)
            {
                return;
            }

            Enabled = false;
            inputSession++;
            nativePreviewActive = false;
            ReleaseInputMethod();
            _ = app.SetTextInputEnabled(false);
        }

        private void ReleaseInputMethod()
        {
            var previous = inputMethod;
            inputMethod = null;
            previous?.Dispose();
        }

        internal bool IsCurrent(OpenHarmonyInputMethod source) => Enabled && inputMethod == source;

        internal void SetWindowMetrics(int left, int top, int height)
        {
            keyboardHeight = height;
            if (drawableOrigin == (left, top))
            {
                return;
            }

            drawableOrigin = (left, top);
            inputMethod?.RefreshCursor();
        }

        internal TextInputRectangle GetScreenCaret(TextInputState state)
        {
            var caret = state.CaretRectangle;
            return caret with { X = caret.X + drawableOrigin.Left, Y = caret.Y + drawableOrigin.Top };
        }

        public void OnTextInput(string text)
        {
            if (!string.IsNullOrEmpty(text))
            {
                TextInput?.Invoke(this, new TextInputReceivedEventArgs(text));
            }
        }

        public string GetClipboardText()
        {
            return OpenHarmonyClipboard.GetText();
        }

        public void SetClipboardText(string text) => OpenHarmonyClipboard.TrySetText(text);

        public Task<bool> TrySetClipboardTextAsync(string text) => Task.FromResult(OpenHarmonyClipboard.TrySetText(text));

        internal TextInputState GetState()
        {
            lock (stateLock)
            {
                return state;
            }
        }

        internal TextInputState ApplyNativeEdit(OpenHarmonyInputMethod source, TextInputEdit edit, TextInputState expectedState)
        {
            return app.InvokeOnRenderThread(() =>
            {
                TextInputState current = GetState();
                if (!IsCurrent(source) || (expectedState != null &&
                    (!ReferenceEquals(current.Text, expectedState.Text) ||
                    current.SelectionAnchor != expectedState.SelectionAnchor ||
                    current.SelectionCaret != expectedState.SelectionCaret ||
                    current.IsSecure != expectedState.IsSecure || current.IsComposing)))
                {
                    return current;
                }

                applyingNativeCallback = true;
                try
                {
                    TextInputEditEventArgs args = new(edit);
                    TextEdit?.Invoke(this, args);
                    if (IsCurrent(source)) SetState(args.AcceptedState);
                    return args.AcceptedState;
                }
                finally
                {
                    applyingNativeCallback = false;
                }
            });
        }

        internal void ApplyNativeComposition(OpenHarmonyInputMethod source, string text, int selectionStart, int selectionLength)
        {
            app.InvokeOnRenderThread(() =>
            {
                if (!IsCurrent(source))
                {
                    return;
                }

                applyingNativeCallback = true;
                try
                {
                    TextComposition?.Invoke(this, new TextCompositionEventArgs(text, selectionStart, selectionLength));
                    nativePreviewActive = !string.IsNullOrEmpty(text);
                }
                finally
                {
                    applyingNativeCallback = false;
                }
            });
        }

        internal bool ApplyNativePreview(OpenHarmonyInputMethod source, string text, int start, int end)
        {
            return app.InvokeOnRenderThread(() =>
            {
                TextInputState currentState = GetState();
                if (!IsCurrent(source) || currentState.IsSecure)
                {
                    return false;
                }

                applyingNativeCallback = true;
                try
                {
                    bool beginningPreview = !nativePreviewActive && !string.IsNullOrEmpty(text);
                    if (beginningPreview && start >= 0 && end >= start && end <= currentState.Text.Length)
                    {
                        TextInputEditEventArgs editArgs = new(TextInputEdit.SetSelection(start, end));
                        TextEdit?.Invoke(this, editArgs);
                        SetState(editArgs.AcceptedState);
                    }

                    nativePreviewActive = !string.IsNullOrEmpty(text);
                    TextComposition?.Invoke(this, new TextCompositionEventArgs(text, text?.Length ?? 0, 0));
                    return true;
                }
                finally
                {
                    applyingNativeCallback = false;
                }
            });
        }

        public void Dispose()
        {
            Enabled = false;
            ReleaseInputMethod();
        }

        private void SetState(TextInputState inputState)
        {
            lock (stateLock)
            {
                state = inputState ?? TextInputState.CreateEmpty();
            }
        }
    }
}
