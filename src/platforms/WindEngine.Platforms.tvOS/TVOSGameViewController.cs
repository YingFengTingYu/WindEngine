namespace WindEngine.Platforms.tvOS
{
    using GameController;
    using Foundation;
    using UIKit;

    public sealed class TVOSGameViewController : GCEventViewController
    {
        private readonly TVOSNativeTextInputHandler textInputHandler;
        private TVOSHost? app;
        private UIView? gameView;
        private bool usesResponderInput = true;
        public TVOSGameViewController(TVOSNativeTextInputHandler textInputHandler)
        {
            this.textInputHandler = textInputHandler;
            ControllerUserInteractionEnabled = true;
        }

        public override bool CanBecomeFirstResponder => true;

        public override void LoadView()
        {
            View = gameView ?? throw new InvalidOperationException("The tvOS game view is not ready.");
        }

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            View!.BackgroundColor = UIColor.Black;
        }

        public override void ViewDidAppear(bool animated)
        {
            base.ViewDidAppear(animated);
            textInputHandler.RestoreGameFocus();
        }

        public override void ViewDidLayoutSubviews()
        {
            base.ViewDidLayoutSubviews();
            app?.OnViewLayoutChanged();
        }

        public override void ViewSafeAreaInsetsDidChange()
        {
            base.ViewSafeAreaInsetsDidChange();
            app?.OnViewLayoutChanged();
        }

        public void AttachApplication(TVOSHost application) => app = application;
        public void UpdateInputRouting(bool useResponder)
        {
            usesResponderInput = useResponder;
            RestoreInputRouting();
        }

        public void RestoreInputRouting()
        {
            // 有原生控制器时交给 GameController，否则接收系统遥控器的响应链事件。
            bool nativePresented = textInputHandler.IsPresented || PresentedViewController != null;
            bool enabled = nativePresented || usesResponderInput;
            if (ControllerUserInteractionEnabled != enabled)
            {
                ControllerUserInteractionEnabled = enabled;
            }

            if (!nativePresented && !IsFirstResponder)
            {
                BecomeFirstResponder();
            }
        }

        public override void PressesBegan(NSSet<UIPress> presses, UIPressesEvent evt)
        {
            if (!HandlePresses(presses, true))
            {
                base.PressesBegan(presses, evt);
            }
        }

        public override void PressesEnded(NSSet<UIPress> presses, UIPressesEvent evt)
        {
            if (!HandlePresses(presses, false))
            {
                base.PressesEnded(presses, evt);
            }
        }

        public override void PressesCancelled(NSSet<UIPress> presses, UIPressesEvent evt)
        {
            app?.CancelRemotePresses();
            base.PressesCancelled(presses, evt);
        }

        private bool HandlePresses(NSSet<UIPress> presses, bool pressed)
        {
            if (textInputHandler.IsPresented || PresentedViewController != null || app == null)
            {
                return false;
            }

            bool handled = false;
            foreach (UIPress press in presses)
            {
                // Device Hub 的屏幕遥控器通过键盘 HID 事件发送方向和确认。
                UIPressType? type = press.Key == null ? press.Type : press.Key.KeyCode switch
                {
                    UIKeyboardHidUsage.KeyboardUpArrow => UIPressType.UpArrow,
                    UIKeyboardHidUsage.KeyboardDownArrow => UIPressType.DownArrow,
                    UIKeyboardHidUsage.KeyboardLeftArrow => UIPressType.LeftArrow,
                    UIKeyboardHidUsage.KeyboardRightArrow => UIPressType.RightArrow,
                    UIKeyboardHidUsage.KeyboardReturnOrEnter => UIPressType.Select,
                    UIKeyboardHidUsage.KeyboardSpacebar => UIPressType.PlayPause,
                    UIKeyboardHidUsage.KeyboardEscape => UIPressType.Menu,
                    _ => null
                };
                if (type.HasValue)
                {
                    handled |= app.HandleRemotePress(type.Value, pressed, press.Key != null);
                }
            }

            return handled;
        }

        public void SetGameView(UIView view)
        {
            if (IsViewLoaded)
            {
                throw new InvalidOperationException("The tvOS game view cannot change after loading.");
            }

            gameView = view;
        }
    }
}
