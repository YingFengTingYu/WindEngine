namespace WindEngine.Platforms.OpenHarmony
{
    internal sealed class OpenHarmonyTextInputHandler : ITextInputEditHandler, IClipboardHandler, IDisposable
    {
        private readonly OpenHarmonyHost app;
        private readonly OpenHarmonyInputMethod inputMethod;
        private readonly Lock stateLock = new();
        private TextInputState state = TextInputState.CreateEmpty();
        private bool applyingNativeCallback;
        private volatile bool nativePreviewActive;
        public OpenHarmonyTextInputHandler(OpenHarmonyHost app)
        {
            this.app = app ?? throw new ArgumentNullException(nameof(app));
            inputMethod = new OpenHarmonyInputMethod(app);
        }

        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight => 0;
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
                inputMethod.RefreshTextState();
                return;
            }

            _ = app.SetTextInputEnabled(true);
            if (!inputMethod.Attach())
            {
                _ = app.SetTextInputEnabled(false);
                return;
            }

            Enabled = true;
        }

        public void UpdateTextInputState(TextInputState state)
        {
            SetState(state);
            if (!applyingNativeCallback)
            {
                inputMethod.RefreshTextState();
            }
        }

        public void StopTextInput()
        {
            if (!Enabled)
            {
                return;
            }

            inputMethod.Detach();
            _ = app.SetTextInputEnabled(false);
            Enabled = false;
            nativePreviewActive = false;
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

        public void SetClipboardText(string text)
        {
            OpenHarmonyClipboard.SetText(text ?? string.Empty);
        }

        internal TextInputState GetState()
        {
            lock (stateLock)
            {
                return state;
            }
        }

        internal TextInputState ApplyNativeEdit(TextInputEdit edit)
        {
            return app.InvokeOnRenderThread(() =>
            {
                if (!Enabled)
                {
                    return GetState();
                }

                applyingNativeCallback = true;
                try
                {
                    TextInputEditEventArgs args = new(edit);
                    TextEdit?.Invoke(this, args);
                    SetState(args.AcceptedState);
                    return args.AcceptedState;
                }
                finally
                {
                    applyingNativeCallback = false;
                }
            });
        }

        internal void ApplyNativeComposition(string text, int selectionStart, int selectionLength)
        {
            app.InvokeOnRenderThread(() =>
            {
                if (!Enabled)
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

        internal void ApplyNativePreview(string text, int start, int end)
        {
            app.InvokeOnRenderThread(() =>
            {
                if (!Enabled)
                {
                    return;
                }

                applyingNativeCallback = true;
                try
                {
                    TextInputState currentState = GetState();
                    bool beginningPreview = !nativePreviewActive && !string.IsNullOrEmpty(text);
                    if (beginningPreview && start >= 0 && end >= start && end <= currentState.Text.Length)
                    {
                        TextInputEditEventArgs editArgs = new(TextInputEdit.SetSelection(start, end));
                        TextEdit?.Invoke(this, editArgs);
                        SetState(editArgs.AcceptedState);
                    }

                    nativePreviewActive = !string.IsNullOrEmpty(text);
                    TextComposition?.Invoke(this, new TextCompositionEventArgs(text, text?.Length ?? 0, 0));
                }
                finally
                {
                    applyingNativeCallback = false;
                }
            });
        }

        public void Dispose()
        {
            inputMethod.Dispose();
            Enabled = false;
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
