using WindEngine.Input;
namespace WindEngine.Platforms.tvOS
{
    using WindEngine;
    using UIKit;

    public sealed class TVOSNativeTextInputHandler : ITextInputEditHandler, IDisposable
    {
        public TVOSGameViewController? Controller { get; set; }
        public Func<string> ConfirmText { get; set; } = () => "OK";
        public Func<string> CancelText { get; set; } = () => "Cancel";

        public void Dispose()
        {
            Enabled = false;
            inputSession++;
            editor?.DismissViewController(false, null);
            editor?.Dispose();
            editor = null;
            Controller = null;
        }

        private TextInputState state = TextInputState.CreateEmpty();
        private UIAlertController? editor;
        private bool dismissing;
        private bool draftMultiline;
        private int inputSession;
        private int editorSession;
        private string originalText = string.Empty;
        private (int Anchor, int Caret) originalSelection;
        private string[] draftLines = [];
        private int lineIndex;
        private (int Anchor, int Caret) draftSelection;
        public bool Enabled { get; private set; }
        public bool IsPresented => Enabled || editor != null || dismissing;
        public int VirtualKeyboardHeight => 0;

        public event EventHandler<TextInputReceivedEventArgs>? TextInput = delegate
        {
        };
        public event EventHandler<TextCompositionEventArgs>? TextComposition = delegate
        {
        };
        public event EventHandler<TextInputEditEventArgs>? TextEdit = delegate
        {
        };
        public void StartTextInput(TextInputState inputState)
        {
            int session = ++inputSession;
            state = inputState;
            originalText = inputState.Text;
            originalSelection = (inputState.SelectionAnchor, inputState.SelectionCaret);
            draftMultiline = state.Multiline;
            draftLines = draftMultiline ? state.Text.Split('\n') : [state.Text];
            lineIndex = draftMultiline ? state.Text.AsSpan(0, state.SelectionCaret).Count('\n') : 0;
            int lineStart = GetDraftLineStart();
            draftSelection = (state.SelectionAnchor - lineStart, state.SelectionCaret - lineStart);
            Enabled = true;
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (!Enabled || session != inputSession) return;
                if (editor == null) ShowEditor();
                else if (editorSession != session) DismissEditor();
            });
        }

        public void UpdateTextInputState(TextInputState inputState)
        {
            bool secureChanged = state.IsSecure != inputState.IsSecure;
            state = inputState;
            if (!Enabled || !secureChanged) return;
            int session = inputSession;
            if (Foundation.NSThread.IsMain) RefreshSecureEditor(session);
            else UIApplication.SharedApplication.BeginInvokeOnMainThread(() => RefreshSecureEditor(session));
        }

        private void RefreshSecureEditor(int session)
        {
            if (!Enabled || session != inputSession || session != editorSession || dismissing ||
                editor?.TextFields?[0] is not { } field) return;
            string line = field.Text ?? string.Empty;
            draftSelection = GetLineSelection(field, line);
            draftLines[lineIndex] = line;
            field.SecureTextEntry = state.IsSecure;
            // Re-present the keyboard so the full-screen editor picks up the new trait.
            DismissEditor();
        }

        private void ShowEditor()
        {
            TVOSGameViewController? controller = Controller;
            if (!Enabled || dismissing || editor != null || controller == null)
            {
                return;
            }

            UIAlertController dialog = UIAlertController.Create(draftMultiline ? $"{lineIndex + 1} / {draftLines.Length}" : null, null, UIAlertControllerStyle.Alert);
            editor = dialog;
            int session = editorSession = inputSession;
            dialog.AddTextField(field =>
            {
                field.SecureTextEntry = state.IsSecure;
                field.Text = draftLines[lineIndex];
                field.AutocorrectionType = UITextAutocorrectionType.No;
                field.ReturnKeyType = UIReturnKeyType.Done;
            });
            if (draftMultiline)
            {
                // tvOS presents a single-field system keyboard. Keep the full draft until confirmation.
                void EditLine(string title, Action<List<string>> change)
                {
                    dialog.AddAction(UIAlertAction.Create(title, UIAlertActionStyle.Default, _ =>
                    {
                        if (!Enabled || session != inputSession || editor != dialog) return;
                        UITextField field = dialog.TextFields![0];
                        var lines = draftLines.ToList();
                        string text = field.Text ?? string.Empty;
                        int caret = GetLineSelection(field, text).Caret;
                        draftSelection = (caret, caret);
                        lines[lineIndex] = text;
                        change(lines);
                        draftLines = lines.ToArray();
                        DismissEditor();
                    }));
                }
                if (lineIndex > 0) EditLine("↑", _ => lineIndex--);
                if (lineIndex + 1 < draftLines.Length) EditLine("↓", _ => lineIndex++);
                EditLine("↵", lines =>
                {
                    lines.Insert(++lineIndex, string.Empty);
                    draftSelection = (0, 0);
                });
                if (lineIndex > 0) EditLine("⌫ ↵", lines =>
                {
                    int join = lines[lineIndex - 1].Length;
                    draftSelection = (join, join);
                    lines[lineIndex - 1] += lines[lineIndex];
                    lines.RemoveAt(lineIndex--);
                });
            }
            dialog.AddAction(UIAlertAction.Create(ConfirmText(), UIAlertActionStyle.Default, _ => FinishEditor(dialog, true)));
            dialog.AddAction(UIAlertAction.Create(CancelText(), UIAlertActionStyle.Cancel, _ => FinishEditor(dialog, false)));
            controller.ControllerUserInteractionEnabled = true;
            controller.PresentViewController(dialog, true, () =>
            {
                if (!Enabled || session != inputSession || editor != dialog) return;
                UITextField field = dialog.TextFields![0];
                field.BecomeFirstResponder();
                var (start, end) = GetVisibleSelection();
                var from = field.GetPosition(field.BeginningOfDocument, start);
                var to = field.GetPosition(field.BeginningOfDocument, end);
                if (from != null && to != null) field.SelectedTextRange = field.GetTextRange(from, to);
            });
        }

        private int GetDraftLineStart()
        {
            int offset = 0;
            for (int i = 0; i < lineIndex; i++) offset += draftLines[i].Length + 1;
            return offset;
        }

        private (int Start, int End) GetVisibleSelection()
        {
            string line = draftLines[lineIndex];
            int start = TextInputState.NormalizeUtf16Index(line, Math.Min(draftSelection.Anchor, draftSelection.Caret));
            int end = TextInputState.NormalizeUtf16Index(line, Math.Max(draftSelection.Anchor, draftSelection.Caret));
            return (start, end);
        }

        private (int Anchor, int Caret) GetLineSelection(UITextField field, string text)
        {
            if (field.SelectedTextRange is not { } selection) return (text.Length, text.Length);

            var origin = field.BeginningOfDocument;
            var range = ((int)field.GetOffsetFromPosition(origin, selection.Start), (int)field.GetOffsetFromPosition(origin, selection.End));
            // UIKit exposes only the ordered portion of the selection visible in
            // this line. An untouched selection can keep its original endpoints.
            return text == draftLines[lineIndex] && range == GetVisibleSelection() ? draftSelection : range;
        }

        private void FinishEditor(UIAlertController dialog, bool accept)
        {
            if (editor != dialog || editorSession != inputSession || !Enabled)
            {
                return;
            }

            int session = inputSession;
            bool submit = accept && !draftMultiline;
            Enabled = false;
            TextComposition(this, new TextCompositionEventArgs(string.Empty, 0, 0));
            if (accept && session == inputSession)
            {
                UITextField field = dialog.TextFields![0];
                string line = field.Text ?? string.Empty;
                var (anchor, caret) = GetLineSelection(field, line);
                int lineStart = GetDraftLineStart();
                draftLines[lineIndex] = line;
                string text = string.Join('\n', draftLines);
                anchor += lineStart;
                caret += lineStart;
                if (state.Text != originalText)
                {
                    if (text == originalText && (anchor, caret) == originalSelection)
                        (text, anchor, caret) = (state.Text, state.SelectionAnchor, state.SelectionCaret);
                    else
                        (text, anchor, caret) = TextInputDraft.Merge(originalText, text, state.Text, anchor, caret, state.MaxLength);
                }
                else text = TextInputState.TruncateUtf16(text, state.MaxLength);

                anchor = TextInputState.NormalizeUtf16Index(text, anchor);
                caret = TextInputState.NormalizeUtf16Index(text, caret);
                TextInputEdit edit = text == state.Text
                    ? TextInputEdit.SetSelection(anchor, caret)
                    : TextInputEdit.ReplaceRange(0, state.Text.Length, text, anchor, caret);
                TextEdit(this, new TextInputEditEventArgs(edit));
            }

            DismissEditor(() =>
            {
                if (submit && session == inputSession)
                {
                    TextInput(this, new TextInputReceivedEventArgs('\r'));
                }
            });
        }

        public void StopTextInput()
        {
            Enabled = false;
            int session = ++inputSession;
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (!Enabled && session == inputSession)
                {
                    DismissEditor();
                }
            });
        }

        private void DismissEditor(Action? completed = null)
        {
            UIAlertController? dialog = editor;
            if (dialog == null || dismissing)
            {
                return;
            }

            dismissing = true;
            // 从呈现者关闭整条模态链；直接关闭 dialog 只会收起 tvOS 的全屏键盘。
            UIViewController presenter = dialog.PresentingViewController ?? Controller!;
            presenter.DismissViewController(false, () =>
            {
                editor = null;
                dismissing = false;
                RestoreGameFocus();
                completed?.Invoke();
                dialog.Dispose();
                if (Enabled)
                {
                    ShowEditor();
                }
            });
        }

        internal void RestoreGameFocus()
        {
            if (Controller is TVOSGameViewController controller)
            {
                controller.RestoreInputRouting();
            }
        }
    }
}
