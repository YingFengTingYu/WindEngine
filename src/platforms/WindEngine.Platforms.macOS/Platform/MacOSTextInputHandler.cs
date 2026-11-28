namespace WindEngine.Platforms.macOS
{
    using AppKit;
    using WindEngine;
    using System;

    public sealed class MacOSTextInputHandler : ITextInputHandler, IClipboardHandler
    {
        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight => 0;
        public bool IsComposing => view?.HasMarkedText == true;

        public event EventHandler<TextInputReceivedEventArgs> TextInput = delegate
        {
        };
        public event EventHandler<TextCompositionEventArgs> TextComposition = delegate
        {
        };
        private MacOSGameView? view;
        private TextInputState state = TextInputState.CreateEmpty();
        internal TextInputRectangle CaretRectangle => state.CaretRectangle;

        public void AttachView(MacOSGameView? textInputView)
        {
            if (view != null || textInputView == null)
            {
                return;
            }

            view = textInputView;
        }

        public void StartTextInput(TextInputState inputState)
        {
            state = inputState ?? TextInputState.CreateEmpty();
            Enabled = true;
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (Enabled && view != null)
                {
                    view.Window?.MakeFirstResponder(view);
                }
            });
        }

        public void UpdateTextInputState(TextInputState inputState)
        {
            state = inputState ?? TextInputState.CreateEmpty();
        }

        public void StopTextInput()
        {
            if (!Enabled)
            {
                return;
            }

            Enabled = false;
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (view != null)
                {
                    view.CancelTextComposition();
                    view.Window?.MakeFirstResponder(view);
                }
            });
        }

        public void OnTextComposition(string text, int selectionStart, int selectionLength)
        {
            if (Enabled)
            {
                TextComposition(this, new TextCompositionEventArgs(text, selectionStart, selectionLength));
            }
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
            return NSPasteboard.GeneralPasteboard.GetStringForType(NSPasteboard.NSPasteboardTypeString) ?? string.Empty;
        }

        public void SetClipboardText(string text)
        {
            NSPasteboard pasteboard = NSPasteboard.GeneralPasteboard;
            pasteboard.ClearContents();
            pasteboard.SetStringForType(text ?? string.Empty, NSPasteboard.NSPasteboardTypeString);
        }
    }
}
