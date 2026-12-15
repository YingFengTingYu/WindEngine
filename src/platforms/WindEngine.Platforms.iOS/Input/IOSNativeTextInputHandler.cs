using WindEngine.Input;
namespace WindEngine.Platforms.iOS.Input
{
    using AudioToolbox;
    using CoreAnimation;
    using CoreGraphics;
    using Foundation;
    using WindEngine;
        using System.Collections.Generic;
    using UIKit;

    public sealed class IOSNativeTextInputHandler : ITextInputEditHandler, ISoftwareKeyboardHandler, IAsyncClipboardHandler, IAsyncClipboardReader, IDisposable
    {
        private UIView? gameView;
        private IOSHiddenTextView? textView;
        private IOSHiddenTextViewDelegate? textViewDelegate;
        private NSObject? keyboardFrameObserver;
        private NSObject? keyboardWillHideObserver;
        private TextInputState state = TextInputState.CreateEmpty();
        private readonly AppleTextInputChanges nativeChanges = new();
        private bool applyingContext;
        private int inputSession;
        private int nativeSession;
        private CGRect keyboardFrame;
        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight => Enabled && gameView != null && !keyboardFrame.IsEmpty
            ? GetKeyboardOverlapInDrawablePixels(gameView, keyboardFrame) : 0;

        public event EventHandler<TextInputReceivedEventArgs> TextInput = delegate
        {
        };
        public event EventHandler<TextCompositionEventArgs> TextComposition = delegate
        {
        };
        public event EventHandler<TextInputEditEventArgs> TextEdit = delegate
        {
        };
        public string GetClipboardText() => AppleClipboard.Read();
        public Task<string> TryGetClipboardTextAsync() => AppleClipboard.ReadAsync();
        public void SetClipboardText(string text) => _ = AppleClipboard.WriteAsync(text);
        public Task<bool> TrySetClipboardTextAsync(string text) => AppleClipboard.WriteAsync(text);

        public void AttachView(UIView view)
        {
            if (textView != null)
            {
                return;
            }

            gameView = view;
            textView = new IOSHiddenTextView(new CGRect(0, 0, 1, 1))
            {
                ReturnKeyType = UIReturnKeyType.Done,
                ScrollEnabled = false,
                Hidden = true
            };
            textViewDelegate = new IOSHiddenTextViewDelegate(this);
            textView.Delegate = textViewDelegate;
            view.InsertSubview(textView, 0);
            keyboardFrameObserver = UIKeyboard.Notifications.ObserveWillChangeFrame((_, args) =>
            {
                keyboardFrame = args.FrameEnd;
            });
            keyboardWillHideObserver = UIKeyboard.Notifications.ObserveWillHide((_, _) =>
            {
                keyboardFrame = CGRect.Empty;
            });
        }

        public void Dispose()
        {
            Enabled = false;
            keyboardFrameObserver?.Dispose();
            keyboardFrameObserver = null;
            keyboardFrame = CGRect.Empty;
            keyboardWillHideObserver?.Dispose();
            keyboardWillHideObserver = null;
            if (textView != null)
            {
                textView.Delegate = null;
                textView.RemoveFromSuperview();
                textView.Dispose();
                textView = null;
            }

            textViewDelegate?.Dispose();
            textViewDelegate = null;
            gameView = null;
        }

        public void StartTextInput(TextInputState inputState)
        {
            int session = ++inputSession;
            state = inputState ?? TextInputState.CreateEmpty();
            Enabled = true;
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (!IsCurrentSession(session) || textView == null)
                {
                    return;
                }

                nativeChanges.Reset();
                ApplyStateToNativeView(state);
                nativeSession = session;
                textView.BecomeFirstResponder();
            });
        }

        void ISoftwareKeyboardHandler.RequestSoftwareKeyboard(bool fromTouch)
        {
            int session = inputSession;
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                // Dismissing the software keyboard can end UIKit focus while the game editor stays focused.
                if (IsCurrentSession(session) && nativeSession == session && textView is { IsFirstResponder: false } view)
                {
                    view.BecomeFirstResponder();
                }
            });
        }

        public void UpdateTextInputState(TextInputState inputState)
        {
            TextInputState previous = state;
            state = inputState ?? TextInputState.CreateEmpty();
            int session = inputSession;
            bool cancelledComposition = previous.IsComposing && !state.IsComposing;
            bool secureChanged = previous.IsSecure != state.IsSecure;
            if (Enabled && nativeSession == session && NSThread.IsMain &&
                (secureChanged || cancelledComposition && textView?.MarkedTextRange is { IsEmpty: false }))
            {
                ApplyStateToNativeView(state);
                return;
            }

            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (IsCurrentSession(session) && nativeSession == session &&
                    (secureChanged || textView?.MarkedTextRange is not { IsEmpty: false } || cancelledComposition && !state.IsComposing))
                {
                    ApplyStateToNativeView(state);
                }
            });
        }

        public void StopTextInput()
        {
            if (!Enabled)
            {
                return;
            }

            Enabled = false;
            int session = ++inputSession;
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (!Enabled && inputSession == session)
                {
                    textView?.ResignFirstResponder();
                    RestoreGameFocus();
                }
            });
        }

        internal void RestoreGameFocus()
        {
            if (!Enabled && gameView?.Window != null)
            {
                gameView.BecomeFirstResponder();
            }
        }

        private bool IsCurrentSession(int session) => Enabled && inputSession == session;

        internal void OnNativeContextChanged(UITextView sender)
        {
            int session = inputSession;
            if (!Enabled || applyingContext || nativeSession != session)
            {
                return;
            }

            string text = sender.Text ?? string.Empty;
            NSRange selection = sender.SelectedRange;
            int selectionAnchor = (int)Math.Clamp((long)selection.Location, 0, text.Length);
            int selectionCaret = selectionAnchor + (int)Math.Clamp((long)selection.Length, 0, text.Length - selectionAnchor);
            if (sender.MarkedTextRange is { IsEmpty: false } markedRange)
            {
                string markedText = sender.TextInRange(markedRange) ?? string.Empty;
                int markedStart = (int)Math.Clamp((long)sender.GetOffsetFromPosition(sender.BeginningOfDocument, markedRange.Start), 0, text.Length);
                TextComposition(this, nativeChanges.ObserveMarkedText(state.Text, text, markedStart, markedText, selectionAnchor, selectionCaret));
                return;
            }

            if (nativeChanges.RemovedMarkedReplacement(state.Text, text))
            {
                // Erasing the last marked character can leave just the prefix
                // and suffix in UIKit. Restore the committed selection.
                nativeChanges.Reset();
                TextComposition(this, new TextCompositionEventArgs(string.Empty, 0, 0));
                if (IsCurrentSession(session)) ApplyStateToNativeView(state);
                return;
            }

            bool endedComposition = nativeChanges.IsComposing;
            TextInputEdit edit = nativeChanges.CreateEdit(state.Text, text, selectionAnchor, selectionCaret);
            if (endedComposition)
            {
                TextComposition(this, new TextCompositionEventArgs(string.Empty, 0, 0));
                if (!IsCurrentSession(session)) return;
            }
            else if (edit.Kind == TextInputEditKind.SetSelection &&
                state.SelectionStart == selectionAnchor && state.SelectionEnd == selectionCaret)
            {
                return;
            }

            TextInputEditEventArgs args = new(edit);
            TextEdit(this, args);
            // A TextChanged callback can start a different field before the edit returns.
            if (!IsCurrentSession(session)) return;
            state = args.AcceptedState;
            if (state.Text != text || state.SelectionStart != selectionAnchor || state.SelectionEnd != selectionCaret)
            {
                ApplyStateToNativeView(state);
            }
        }

        internal bool ShouldChangeText(UITextView sender, NSRange range, string replacementText)
        {
            if (!Enabled || applyingContext)
            {
                return true;
            }

            int session = inputSession;
            if (nativeSession != session) return false;

            if (replacementText != "\n" || (state.Multiline && sender.MarkedTextRange is not { IsEmpty: false }))
            {
                nativeChanges.ProposeReplacement(sender.Text ?? string.Empty, (long)range.Location, (long)range.Length, replacementText);
                return true;
            }

            if (textView?.MarkedTextRange is { IsEmpty: false })
            {
                textView.UnmarkText();
                if (IsCurrentSession(session)) OnNativeContextChanged(textView);
                return false;
            }

            TextInput(this, new TextInputReceivedEventArgs('\r'));
            if (IsCurrentSession(session)) StopTextInput();
            return false;
        }

        private void ApplyStateToNativeView(TextInputState inputState)
        {
            if (textView == null)
            {
                return;
            }

            applyingContext = true;
            try
            {
                var returnKey = inputState.Multiline ? UIReturnKeyType.Default : UIReturnKeyType.Done;
                bool returnKeyChanged = textView.ReturnKeyType != returnKey;
                bool secureChanged = textView.SecureTextEntry != inputState.IsSecure;
                bool hasMarkedText = textView.MarkedTextRange is { IsEmpty: false };
                if (hasMarkedText) textView.UnmarkText();
                if (returnKeyChanged) textView.ReturnKeyType = returnKey;
                if (secureChanged) textView.SecureTextEntry = inputState.IsSecure;
                if (hasMarkedText || secureChanged || textView.Text != inputState.Text)
                {
                    nativeChanges.Reset();
                    textView.Text = inputState.Text;
                }
                if ((returnKeyChanged || secureChanged) && textView.IsFirstResponder) textView.ReloadInputViews();

                var selection = new NSRange(inputState.SelectionStart, inputState.SelectionEnd - inputState.SelectionStart);
                if (!textView.SelectedRange.Equals(selection))
                {
                    textView.SelectedRange = selection;
                }
            }
            finally
            {
                applyingContext = false;
            }
        }

        private static int GetKeyboardOverlapInDrawablePixels(UIView view, CGRect keyboardFrame)
        {
            if (view.Window is not { } window) return 0;
            CGRect converted = view.ConvertRectFromCoordinateSpace(keyboardFrame, window.Screen.CoordinateSpace);
            CGRect covered = CGRect.Intersect(view.Bounds, converted);
            if (covered.IsEmpty || covered.Bottom < view.Bounds.Bottom) return 0;
            double scale = view is MetalKit.MTKView metalView && metalView.Bounds.Height > 0 ? metalView.DrawableSize.Height / metalView.Bounds.Height : view.ContentScaleFactor;
            return (int)Math.Round(covered.Height * scale);
        }
    }

    internal sealed class IOSHiddenTextView : UITextView
    {
        public IOSHiddenTextView(CGRect frame) : base(frame)
        {
        }

        public override bool CanBecomeFirstResponder => true;
    }

    internal sealed class IOSHiddenTextViewDelegate : UITextViewDelegate
    {
        private readonly IOSNativeTextInputHandler handler;
        public IOSHiddenTextViewDelegate(IOSNativeTextInputHandler handler)
        {
            this.handler = handler ?? throw new ArgumentNullException(nameof(handler));
        }

        public override void Changed(UITextView textView)
        {
            handler.OnNativeContextChanged(textView);
        }

        public override void SelectionChanged(UITextView textView)
        {
            handler.OnNativeContextChanged(textView);
        }

        public override bool ShouldChangeText(UITextView textView, NSRange range, string text)
        {
            return handler.ShouldChangeText(textView, range, text);
        }
    }
}
