using WindEngine.Input;
namespace WindEngine.Platforms.macOS.Input
{
    using AppKit;
    using Foundation;
    using WindEngine;
    using System;

    public sealed class MacOSTextInputHandler : ITextInputEditHandler, IClipboardHandler
    {
        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight => 0;
        public bool IsComposing => view?.HasMarkedText == true;

        public event EventHandler<TextInputReceivedEventArgs>? TextInput = delegate
        {
        };
        public event EventHandler<TextCompositionEventArgs>? TextComposition = delegate
        {
        };
        public event EventHandler<TextInputEditEventArgs>? TextEdit;
        private MacOSGameView? view;
        internal TextInputState State { get; private set; } = TextInputState.CreateEmpty();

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
            State = inputState ?? TextInputState.CreateEmpty();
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
            TextInputState previous = State;
            State = inputState ?? TextInputState.CreateEmpty();
            bool endedComposition = previous.IsComposing && !State.IsComposing;
            if (endedComposition || previous.Text != State.Text || previous.SelectionAnchor != State.SelectionAnchor ||
                previous.SelectionCaret != State.SelectionCaret)
            {
                CancelTextComposition();
            }

            if (view is { } inputView && (previous.CaretRectangle != State.CaretRectangle ||
                previous.ControlRectangle != State.ControlRectangle || previous.Text != State.Text ||
                previous.IsComposing != State.IsComposing))
            {
                void InvalidateCoordinates() => inputView.InputContext?.InvalidateCharacterCoordinates();
                if (NSThread.IsMain) InvalidateCoordinates();
                else NSApplication.SharedApplication.BeginInvokeOnMainThread(InvalidateCoordinates);
            }
        }

        public void StopTextInput()
        {
            if (!Enabled)
            {
                return;
            }

            Enabled = false;
            CancelTextComposition();
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (!Enabled && view != null)
                {
                    view.Window?.MakeFirstResponder(view);
                }
            });
        }

        public void OnTextComposition(string text, int selectionStart, int selectionLength)
            => OnTextComposition(new TextCompositionEventArgs(text, selectionStart, selectionLength));

        internal void OnTextComposition(TextCompositionEventArgs composition)
        {
            if (Enabled)
            {
                TextComposition(this, composition);
            }
        }

        internal void OnTextEdit(TextInputEdit edit)
        {
            if (!Enabled || TextEdit is not { } handler) return;

            TextInputState previous = State;
            TextInputEditEventArgs args = new(edit);
            handler(this, args);
            if (ReferenceEquals(State, previous)) State = args.AcceptedState;
        }

        private void CancelTextComposition()
        {
            if (view?.HasMarkedText != true) return;

            if (NSThread.IsMain)
            {
                view.CancelTextComposition();
            }
            else
            {
                NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
                {
                    if (!Enabled || !State.IsComposing) view.CancelTextComposition();
                });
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
