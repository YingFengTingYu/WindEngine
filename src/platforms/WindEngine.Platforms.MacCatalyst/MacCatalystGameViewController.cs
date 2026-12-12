using WindEngine.Platforms.MacCatalyst.Input;
namespace WindEngine.Platforms.MacCatalyst
{
    using UIKit;

    public sealed class MacCatalystGameViewController : UIViewController
    {
        private readonly MacCatalystNativeTextInputHandler textInputHandler;
        private MacCatalystHost? app;
        private UIView? gameView;
        public MacCatalystGameViewController(MacCatalystInputSource inputSource, MacCatalystNativeTextInputHandler textInputHandler)
        {
            _ = inputSource ?? throw new ArgumentNullException(nameof(inputSource));
            this.textInputHandler = textInputHandler ?? throw new ArgumentNullException(nameof(textInputHandler));
        }

        public override void LoadView()
        {
            View = gameView ?? throw new InvalidOperationException("The Mac Catalyst graphics backend did not provide a view.");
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
            return UIInterfaceOrientationMask.Landscape;
        }

        public void AttachApplication(MacCatalystHost application)
        {
            app = application ?? throw new ArgumentNullException(nameof(application));
        }

        public void SetGameView(UIView view)
        {
            if (IsViewLoaded)
            {
                throw new InvalidOperationException("The Mac Catalyst game view cannot be changed after loading the view controller.");
            }

            gameView = view ?? throw new ArgumentNullException(nameof(view));
        }
    }
}
