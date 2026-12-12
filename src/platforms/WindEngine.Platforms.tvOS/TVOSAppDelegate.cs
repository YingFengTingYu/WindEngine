using WindEngine.Audio.Decoding;
using Foundation;
using UIKit;

namespace WindEngine.Platforms.tvOS
{
    public abstract class TVOSAppDelegate : UIApplicationDelegate
    {
        private TVOSHost host;
        private UIWindow gameWindow;
        private TVOSGameViewController controller;
        protected abstract App CreateApp(AppHostServices services);
        protected virtual TVOSHostOptions HostOptions => new();

        protected virtual TVOSGraphicsDrivers CreateGraphicsDrivers() => TVOSGraphicsDrivers.CreateDefault();
        protected virtual IRegistry CreateRegistry() => null;
        protected virtual MusicDecoderRegistry CreateMusicDecoders() => MusicDecoderRegistry.CreateDefault();
        public override bool FinishedLaunching(UIApplication application, NSDictionary launchOptions) => true;
        public override UISceneConfiguration GetConfiguration(UIApplication application, UISceneSession connectingSceneSession, UISceneConnectionOptions options) => new("WindEngine", connectingSceneSession.Role)
        {
            SceneType = typeof(UIWindowScene),
            DelegateType = typeof(TVOSSceneDelegate)
        };
        internal UIWindow ConnectScene(UIWindowScene scene)
        {
            if (gameWindow != null)
            {
                gameWindow.WindowScene = scene;
                gameWindow.MakeKeyAndVisible();
                host.OnViewLayoutChanged();
                return gameWindow;
            }

            TVOSNativeTextInputHandler textInput = new();
            TVOSInputSource input = new(() => textInput.IsPresented || controller?.PresentedViewController != null);
            controller = new TVOSGameViewController(textInput);
            textInput.Controller = controller;
            gameWindow = new UIWindow(scene);
            try
            {
                host = new TVOSHost(gameWindow, controller, input, textInput, CreateApp, HostOptions, CreateGraphicsDrivers(), CreateRegistry(), CreateMusicDecoders());
                host.ExitRequested += OnExitRequested;
                controller.AttachApplication(host);
                gameWindow.RootViewController = controller;
                gameWindow.MakeKeyAndVisible();
                return gameWindow;
            }
            catch
            {
                host?.Dispose();
                controller.Dispose();
                gameWindow.Dispose();
                gameWindow = null;
                throw;
            }
        }

        // iOS does not offer a normal application-termination API. Games can present their own
        // finished screen; the host stops rendering and persists Registry before raising this hook.
        protected virtual void OnExitRequested()
        {
        }

        internal void SetSceneActive(UIScene scene, bool active)
        {
            if (gameWindow?.WindowScene != scene || host == null)
            {
                return;
            }

            host.SetActive(active);
            if (active)
            {
                host.OnViewLayoutChanged();
                host.Start();
            }
        }

        internal void EnterSceneBackground(UIScene scene)
        {
            if (gameWindow?.WindowScene == scene)
            {
                host?.EnterBackground();
            }
        }

        internal void DisconnectScene(UIScene scene)
        {
            if (gameWindow?.WindowScene != scene)
            {
                return;
            }

            host?.EnterBackground();
            gameWindow.Hidden = true;
            gameWindow.WindowScene = null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                host?.Dispose();
                host = null;
                controller?.Dispose();
                controller = null;
                gameWindow?.Dispose();
                gameWindow = null;
            }

            base.Dispose(disposing);
        }
    }
}
