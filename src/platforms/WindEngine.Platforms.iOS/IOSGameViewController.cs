using WindEngine.Platforms.iOS.Input;
namespace WindEngine.Platforms.iOS
{
    using UIKit;

    public sealed class IOSGameViewController : UIViewController
    {
        private readonly IOSNativeTextInputHandler textInputHandler;
        private IOSHost? app;
        private UIView? gameView;
        public IOSGameViewController(IOSInputSource inputSource, IOSNativeTextInputHandler textInputHandler)
        {
            _ = inputSource ?? throw new ArgumentNullException(nameof(inputSource));
            this.textInputHandler = textInputHandler ?? throw new ArgumentNullException(nameof(textInputHandler));
        }

        public override void LoadView()
        {
            View = gameView ?? throw new InvalidOperationException("The iOS graphics backend did not provide a view.");
            textInputHandler.AttachView(View);
        }

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            View!.BackgroundColor = UIColor.Black;
            View.BecomeFirstResponder();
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

        public override bool PrefersStatusBarHidden()
        {
            return true;
        }

        // 全屏游戏优先接收边缘操作，减少系统手势打断选卡和拖动。
        public override UIRectEdge PreferredScreenEdgesDeferringSystemGestures => UIRectEdge.All;

        public override UIInterfaceOrientationMask GetSupportedInterfaceOrientations()
        {
            return app?.SupportedOrientations ?? UIInterfaceOrientationMask.Landscape;
        }

        public void AttachApplication(IOSHost application)
        {
            app = application ?? throw new ArgumentNullException(nameof(application));
        }

        public void SetGameView(UIView view)
        {
            if (IsViewLoaded)
            {
                throw new InvalidOperationException("The iOS game view cannot be changed after loading the view controller.");
            }

            gameView = view ?? throw new ArgumentNullException(nameof(view));
        }
    }
}
