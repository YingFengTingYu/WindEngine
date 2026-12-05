namespace WindEngine.Platforms.MacCatalyst
{
    using AudioToolbox;
    using CoreAnimation;
    using CoreGraphics;
    using Foundation;
    using WindEngine;
    using System.Collections.Generic;
    using UIKit;

    public sealed class MacCatalystNativeTextInputHandler : ITextInputEditHandler, IDisposable
    {
        private UIView? gameView;
        private MacCatalystHiddenTextView? textView;
        private MacCatalystHiddenTextViewDelegate? textViewDelegate;
        private NSObject? keyboardWillShowObserver;
        private NSObject? keyboardWillHideObserver;
        private TextInputState state = TextInputState.CreateEmpty();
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

                ApplyStateToNativeView(state);
                textView.BecomeFirstResponder();
            });
        }

        public void UpdateTextInputState(TextInputState inputState)
        {
            state = inputState ?? TextInputState.CreateEmpty();
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (Enabled && textView?.MarkedTextRange is not { IsEmpty: false })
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
            int selectionAnchor = Math.Clamp(checked((int)selection.Location), 0, text.Length);
            int selectionCaret = Math.Clamp(checked((int)(selection.Location + selection.Length)), selectionAnchor, text.Length);
            if (sender.MarkedTextRange is { IsEmpty: false } markedRange)
            {
                string markedText = sender.TextInRange(markedRange) ?? string.Empty;
                int markedStart = checked((int)sender.GetOffsetFromPosition(sender.BeginningOfDocument, markedRange.Start));
                TextComposition(this, new TextCompositionEventArgs(markedText, Math.Clamp(selectionAnchor - markedStart, 0, markedText.Length), Math.Clamp(selectionCaret - selectionAnchor, 0, markedText.Length)));
                return;
            }

            TextComposition(this, new TextCompositionEventArgs(string.Empty, 0, 0));
            TextInputEdit edit = CreateEdit(state, text, selectionAnchor, selectionCaret);
            TextInputEditEventArgs args = new(edit);
            TextEdit(this, args);
            state = args.AcceptedState;
            if (state.Text != text || state.SelectionStart != selectionAnchor || state.SelectionEnd != selectionCaret)
            {
                ApplyStateToNativeView(state);
            }
        }

        internal bool ShouldChangeText(string replacementText)
        {
            if (replacementText != "\n")
            {
                return true;
            }

            if (textView?.MarkedTextRange is { IsEmpty: false })
            {
                textView.UnmarkText();
                OnNativeContextChanged(textView);
                return false;
            }

            if (state.Multiline) return true;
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
                textView.Text = inputState.Text;
                textView.SelectedRange = new NSRange(inputState.SelectionStart, inputState.SelectionEnd - inputState.SelectionStart);
            }
            finally
            {
                applyingContext = false;
            }
        }

        private static TextInputEdit CreateEdit(TextInputState previousState, string text, int selectionAnchor, int selectionCaret)
        {
            if (previousState.Text == text)
            {
                return TextInputEdit.SetSelection(selectionAnchor, selectionCaret);
            }

            int prefixLength = 0;
            int prefixLimit = Math.Min(previousState.Text.Length, text.Length);
            while (prefixLength < prefixLimit && previousState.Text[prefixLength] == text[prefixLength])
            {
                prefixLength++;
            }

            int suffixLength = 0;
            while (suffixLength < previousState.Text.Length - prefixLength && suffixLength < text.Length - prefixLength && previousState.Text[^(suffixLength + 1)] == text[^(suffixLength + 1)])
            {
                suffixLength++;
            }

            return TextInputEdit.ReplaceRange(prefixLength, previousState.Text.Length - suffixLength, text.Substring(prefixLength, text.Length - prefixLength - suffixLength), selectionAnchor, selectionCaret);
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
            return handler.ShouldChangeText(text);
        }
    }
}
