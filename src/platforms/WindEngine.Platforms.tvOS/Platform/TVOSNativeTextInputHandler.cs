namespace WindEngine.Platforms.tvOS
{
    using WindEngine;
    using UIKit;

    public sealed class TVOSNativeTextInputHandler : ITextInputEditHandler, IDisposable
    {
        public TVOSGameViewController Controller { get; set; }
        public Func<string> ConfirmText { get; set; } = () => "OK";
        public Func<string> CancelText { get; set; } = () => "Cancel";

        public void Dispose()
        {
            Enabled = false;
            editor?.DismissViewController(false, null);
            editor?.Dispose();
            editor = null;
            Controller = null;
        }

        private TextInputState state = TextInputState.CreateEmpty();
        private UIAlertController? editor;
        private bool dismissing;
        public bool Enabled { get; private set; }
        public bool IsPresented => Enabled || editor != null || dismissing;
        public int VirtualKeyboardHeight => 0;

        public event EventHandler<TextInputReceivedEventArgs> TextInput = delegate
        {
        };
        public event EventHandler<TextCompositionEventArgs> TextComposition = delegate
        {
        };
        public event EventHandler<TextInputEditEventArgs> TextEdit = delegate
        {
        };
        public void StartTextInput(TextInputState inputState)
        {
            state = inputState;
            Enabled = true;
            UIApplication.SharedApplication.BeginInvokeOnMainThread(ShowEditor);
        }

        public void UpdateTextInputState(TextInputState inputState)
        {
            // 原生键盘确认前保留用户正在编辑的文字，不被游戏每帧更新覆盖。
            state = inputState;
        }

        private void ShowEditor()
        {
            TVOSGameViewController? controller = Controller;
            if (!Enabled || dismissing || editor != null || controller == null)
            {
                return;
            }

            UIAlertController dialog = UIAlertController.Create(null, null, UIAlertControllerStyle.Alert);
            editor = dialog;
            dialog.AddTextField(field =>
            {
                field.Text = state.Text;
                field.AutocorrectionType = UITextAutocorrectionType.No;
                field.ReturnKeyType = UIReturnKeyType.Done;
            });
            dialog.AddAction(UIAlertAction.Create(ConfirmText(), UIAlertActionStyle.Default, _ => FinishEditor(dialog, true)));
            dialog.AddAction(UIAlertAction.Create(CancelText(), UIAlertActionStyle.Cancel, _ => FinishEditor(dialog, false)));
            controller.ControllerUserInteractionEnabled = true;
            controller.PresentViewController(dialog, true, () => dialog.TextFields?[0].BecomeFirstResponder());
        }

        private void FinishEditor(UIAlertController dialog, bool accept)
        {
            if (editor != dialog || !Enabled)
            {
                return;
            }

            string text = TextInputState.TruncateUtf16(dialog.TextFields?[0].Text ?? string.Empty, state.MaxLength);
            Enabled = false;
            TextComposition(this, new TextCompositionEventArgs(string.Empty, 0, 0));
            if (accept)
            {
                TextInputEditEventArgs args = new(TextInputEdit.ReplaceRange(0, state.Text.Length, text, text.Length, text.Length));
                TextEdit(this, args);
                state = args.AcceptedState;
            }

            DismissEditor(() =>
            {
                if (accept)
                {
                    TextInput(this, new TextInputReceivedEventArgs('\r'));
                }
            });
        }

        public void StopTextInput()
        {
            Enabled = false;
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (!Enabled)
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
