namespace WindEngine.Platforms.MacCatalyst
{
    using AudioToolbox;
    using CoreAnimation;
    using CoreGraphics;
    using Foundation;
    using WindEngine;
    using System.Collections.Generic;
    using UIKit;

    public sealed class MacCatalystNativeTextInputHandler : ITextInputEditHandler, IAsyncClipboardHandler, IAsyncClipboardReader, IDisposable
    {
        private UIView? gameView;
        private MacCatalystHiddenTextView? textView;
        private MacCatalystHiddenTextViewDelegate? textViewDelegate;
        private NSObject? keyboardWillShowObserver;
        private NSObject? keyboardWillHideObserver;
        private TextInputState state = TextInputState.CreateEmpty();
        private readonly AppleTextInputChanges nativeChanges = new();
        private bool applyingContext;
        private int virtualKeyboardHeight;
        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight => virtualKeyboardHeight;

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
            textView = new MacCatalystHiddenTextView(new CGRect(0, 0, 1, 1))
            {
                ReturnKeyType = UIReturnKeyType.Done,
                ScrollEnabled = false,
                Hidden = true
            };
            textViewDelegate = new MacCatalystHiddenTextViewDelegate(this);
            textView.Delegate = textViewDelegate;
            view.InsertSubview(textView, 0);
            keyboardWillShowObserver = UIKeyboard.Notifications.ObserveWillShow((_, args) =>
            {
                virtualKeyboardHeight = GetKeyboardOverlapInDrawablePixels(view, args.FrameEnd);
            });
            keyboardWillHideObserver = UIKeyboard.Notifications.ObserveWillHide((_, _) =>
            {
                virtualKeyboardHeight = 0;
            });
        }

        public void Dispose()
        {
            Enabled = false;
            keyboardWillShowObserver?.Dispose();
            keyboardWillShowObserver = null;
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
            state = inputState ?? TextInputState.CreateEmpty();
            Enabled = true;
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (!Enabled || textView == null)
                {
                    return;
                }

                nativeChanges.Reset();
                ApplyStateToNativeView(state);
                textView.BecomeFirstResponder();
            });
        }

        public void UpdateTextInputState(TextInputState inputState)
        {
            TextInputState previous = state;
            state = inputState ?? TextInputState.CreateEmpty();
            bool cancelledComposition = previous.IsComposing && !state.IsComposing;
            if (Enabled && cancelledComposition && NSThread.IsMain && textView?.MarkedTextRange is { IsEmpty: false })
            {
                ApplyStateToNativeView(state);
                return;
            }

            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (Enabled && (textView?.MarkedTextRange is not { IsEmpty: false } || cancelledComposition && !state.IsComposing))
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
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                // 异步关闭前可能已经重新打开输入框，不能抢走新一轮编辑的焦点。
                if (!Enabled)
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

        internal void OnNativeContextChanged(UITextView sender)
        {
            if (!Enabled || applyingContext)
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
                ApplyStateToNativeView(state);
                return;
            }

            bool endedComposition = nativeChanges.IsComposing;
            TextInputEdit edit = nativeChanges.CreateEdit(state.Text, text, selectionAnchor, selectionCaret);
            if (endedComposition)
            {
                TextComposition(this, new TextCompositionEventArgs(string.Empty, 0, 0));
            }
            else if (edit.Kind == TextInputEditKind.SetSelection &&
                state.SelectionStart == selectionAnchor && state.SelectionEnd == selectionCaret)
            {
                return;
            }

            TextInputEditEventArgs args = new(edit);
            TextEdit(this, args);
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

            if (replacementText != "\n" || (state.Multiline && sender.MarkedTextRange is not { IsEmpty: false }))
            {
                nativeChanges.ProposeReplacement(sender.Text ?? string.Empty, (long)range.Location, (long)range.Length, replacementText);
                return true;
            }

            if (textView?.MarkedTextRange is { IsEmpty: false })
            {
                textView.UnmarkText();
                OnNativeContextChanged(textView);
                return false;
            }

            TextInput(this, new TextInputReceivedEventArgs('\r'));
            StopTextInput();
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
                textView.ReturnKeyType = inputState.Multiline ? UIReturnKeyType.Default : UIReturnKeyType.Done;
                bool hasMarkedText = textView.MarkedTextRange is { IsEmpty: false };
                if (hasMarkedText || textView.Text != inputState.Text)
                {
                    nativeChanges.Reset();
                    if (hasMarkedText) textView.UnmarkText();
                    textView.Text = inputState.Text;
                }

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
            CGRect converted = view.ConvertRectFromView(keyboardFrame, null);
            nfloat viewBottom = view.Bounds.Y + view.Bounds.Height;
            nfloat overlap = (nfloat)Math.Max(0.0, (double)(viewBottom - converted.Y));
            double scale = view is MetalKit.MTKView metalView && metalView.Bounds.Height > 0 ? metalView.DrawableSize.Height / metalView.Bounds.Height : view.ContentScaleFactor;
            return Math.Max(0, (int)Math.Round(overlap * scale));
        }
    }

    internal sealed class MacCatalystHiddenTextView : UITextView
    {
        public MacCatalystHiddenTextView(CGRect frame) : base(frame)
        {
        }

        public override bool CanBecomeFirstResponder => true;
    }

    internal sealed class MacCatalystHiddenTextViewDelegate : UITextViewDelegate
    {
        private readonly MacCatalystNativeTextInputHandler handler;
        public MacCatalystHiddenTextViewDelegate(MacCatalystNativeTextInputHandler handler)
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
