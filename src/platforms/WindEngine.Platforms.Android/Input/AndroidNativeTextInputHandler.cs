using WindEngine.Input;
using global::Android.Content;
using global::Android.Views;
using global::Android.Views.InputMethods;

namespace WindEngine.Platforms.Android.Input
{
    internal sealed class AndroidNativeTextInputHandler : ITextInputEditHandler, ISoftwareKeyboardHandler, IClipboardHandler
    {
        private readonly Lock contextLock = new();
        private View view;
        private InputMethodManager inputMethodManager;
        private TextInputState textInputState = TextInputState.CreateEmpty();
        private long inputConnectionId;
        private long textInputSessionId;
        private int nativeCallbackDepth;
        public bool Enabled { get; private set; }

        public int VirtualKeyboardHeight => view is EngineSurfaceView surface
            ? surface.KeyboardHeight : view == null ? 0 : MeasureKeyboardHeight(view);

        internal static int MeasureKeyboardHeight(View view)
        {
            if (view.Height <= 0) return 0;
            var insets = view.RootWindowInsets;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                int bottom = insets?.GetInsets(WindowInsets.Type.Ime()).Bottom ?? 0;
                if (bottom == 0) return 0;
                int[] location = new int[2];
                view.GetLocationInWindow(location);
                int keyboardTop = (view.RootView?.Height ?? view.Height) - bottom;
                return AndroidSafeArea.KeyboardOverlap(location[1], view.Height, keyboardTop);
            }

            using global::Android.Graphics.Rect visibleFrame = new();
            view.GetWindowVisibleDisplayFrame(visibleFrame);
            int[] screen = new int[2];
            view.GetLocationOnScreen(screen);
#pragma warning disable CA1422
            return AndroidSafeArea.KeyboardOverlap(screen[1], view.Height, visibleFrame.Bottom, insets?.StableInsetBottom ?? 0);
#pragma warning restore CA1422
        }

        public event EventHandler<TextInputReceivedEventArgs> TextInput;
        public event EventHandler<TextCompositionEventArgs> TextComposition;
        public event EventHandler<TextInputEditEventArgs> TextEdit;
        public void AttachView(View textInputView)
        {
            view = textInputView;
            inputMethodManager = view?.Context?.GetSystemService(Context.InputMethodService) as InputMethodManager;
            if (Enabled)
            {
                ShowKeyboard();
            }
        }

        public void StartTextInput(TextInputState state)
        {
            if (Enabled)
            {
                return;
            }

            lock (contextLock)
            {
                Enabled = true;
                textInputState = state ?? TextInputState.CreateEmpty();
                textInputSessionId++;
            }

            ShowKeyboard();
        }

        public void UpdateTextInputState(TextInputState state)
        {
            long sessionId;
            long restartId;
            lock (contextLock)
            {
                if (!Enabled)
                {
                    return;
                }

                state ??= TextInputState.CreateEmpty();
                bool optionsChanged = state.IsSecure != textInputState.IsSecure || state.Options != textInputState.Options ||
                                      state.Multiline != textInputState.Multiline;
                bool editorChanged = state.Text != textInputState.Text || state.SelectionAnchor != textInputState.SelectionAnchor ||
                                     state.SelectionCaret != textInputState.SelectionCaret || state.MaxLength != textInputState.MaxLength;
                textInputState = state;
                if (!optionsChanged && (!editorChanged || nativeCallbackDepth != 0))
                {
                    return;
                }

                sessionId = textInputSessionId;
                restartId = ++inputConnectionId;
            }

            PostRestartInput(sessionId, restartId);
        }

        public TextInputState GetTextInputState()
        {
            lock (contextLock)
            {
                return textInputState;
            }
        }

        internal TextInputState BeginInputConnection(out long sessionId, out long connectionId)
        {
            lock (contextLock)
            {
                sessionId = textInputSessionId;
                connectionId = ++inputConnectionId;
                return textInputState;
            }
        }

        internal bool IsCurrentInputConnection(long sessionId, long connectionId)
        {
            lock (contextLock)
            {
                return Enabled && textInputSessionId == sessionId && inputConnectionId == connectionId;
            }
        }

        internal bool ApplyTextInputUpdate(long sessionId, long connectionId, TextInputState proposedState, Func<TextInputState> update)
        {
            lock (contextLock)
            {
                if (!Enabled || sessionId != textInputSessionId || connectionId != inputConnectionId)
                {
                    return false;
                }

                nativeCallbackDepth++;
            }

            TextInputState actualState;
            try
            {
                actualState = update();
            }
            finally
            {
                lock (contextLock)
                {
                    nativeCallbackDepth--;
                }
            }

            lock (contextLock)
            {
                if (!Enabled || sessionId != textInputSessionId || connectionId != inputConnectionId)
                {
                    return false;
                }

                textInputState = actualState;
                return actualState.Text != proposedState.Text || actualState.SelectionAnchor != proposedState.SelectionAnchor || actualState.SelectionCaret != proposedState.SelectionCaret;
            }
        }

        internal TextInputState ApplyTextEdit(TextInputEdit edit)
        {
            TextInputEditEventArgs args = new(edit);
            TextEdit?.Invoke(this, args);
            return args.AcceptedState;
        }

        internal void OnTextComposition(string text, int selectionStart, int selectionLength, (int Start, int End)? replacementRange = null)
        {
            lock (contextLock)
            {
                nativeCallbackDepth++;
            }

            try
            {
                TextComposition?.Invoke(this, new TextCompositionEventArgs(text, selectionStart, selectionLength) { ReplacementRange = replacementRange });
            }
            finally
            {
                lock (contextLock)
                {
                    nativeCallbackDepth--;
                }
            }
        }

        internal void RestartInputConnection(long sessionId, long connectionId)
        {
            long restartId;
            lock (contextLock)
            {
                if (!Enabled || sessionId != textInputSessionId || connectionId != inputConnectionId)
                {
                    return;
                }

                restartId = ++inputConnectionId;
            }

            PostRestartInput(sessionId, restartId);
        }

        private void PostRestartInput(long sessionId, long restartId)
        {
            View target = view;
            target?.Post(() =>
            {
                if (IsCurrentInputConnection(sessionId, restartId))
                {
                    inputMethodManager?.RestartInput(target);
                }
            });
        }

        void ISoftwareKeyboardHandler.RequestSoftwareKeyboard(bool fromTouch) => ShowKeyboard(restartInput: false);

        private void ShowKeyboard(bool restartInput = true)
        {
            long sessionId;
            lock (contextLock)
            {
                sessionId = textInputSessionId;
            }
            View target = view;
            target?.Post(() =>
            {
                lock (contextLock)
                {
                    if (!Enabled || textInputSessionId != sessionId || view != target)
                    {
                        return;
                    }
                }
                if (restartInput)
                {
                    target.RequestFocus();
                    inputMethodManager?.RestartInput(target);
                }
                else if (OperatingSystem.IsAndroidVersionAtLeast(30) &&
                    target.RootWindowInsets?.IsVisible(WindowInsets.Type.Ime()) == true)
                {
                    return;
                }

                inputMethodManager?.ShowSoftInput(target, ShowFlags.Implicit);
            });
        }

        public void StopTextInput()
        {
            if (!Enabled)
            {
                return;
            }

            long sessionId;
            lock (contextLock)
            {
                Enabled = false;
                sessionId = ++textInputSessionId;
                textInputState = TextInputState.CreateEmpty();
            }

            View target = view;
            target?.Post(() =>
            {
                lock (contextLock)
                {
                    if (textInputSessionId != sessionId || view != target)
                    {
                        return;
                    }
                }
                inputMethodManager?.HideSoftInputFromWindow(target.WindowToken, HideSoftInputFlags.None);
            });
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
            global::Android.Content.ClipboardManager clipboard = view?.Context?.GetSystemService(Context.ClipboardService) as global::Android.Content.ClipboardManager;
            ClipData clip = clipboard?.PrimaryClip;
            if (clip == null || clip.ItemCount == 0)
            {
                return string.Empty;
            }

            return clip.GetItemAt(0)?.CoerceToText(view.Context)?.ToString() ?? string.Empty;
        }

        public void SetClipboardText(string text)
        {
            global::Android.Content.ClipboardManager clipboard = view?.Context?.GetSystemService(Context.ClipboardService) as global::Android.Content.ClipboardManager;
            if (clipboard != null)
            {
                clipboard.PrimaryClip = ClipData.NewPlainText(string.Empty, text ?? string.Empty);
            }
        }
    }
}
