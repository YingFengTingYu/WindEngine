using WindEngine.Platforms.iOS.Input;
using WindEngine.Platforms.iOS.Platform;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Decoding;
using Foundation;
using UIKit;

namespace WindEngine.Platforms.iOS
{
    public abstract class IOSAppDelegate : UIApplicationDelegate
    {
        private IOSHost host;
        private UIWindow gameWindow;
        private IOSGameViewController controller;
        protected abstract Application CreateApp(AppHostServices services);
        protected virtual IOSHostOptions HostOptions => new();

        protected virtual IOSGraphicsDrivers CreateGraphicsDrivers() => IOSGraphicsDrivers.CreateDefault();
        protected virtual IRegistry? CreateRegistry() => null;
        protected virtual MusicDecoderRegistry CreateMusicDecoders() => MusicDecoderRegistry.CreateDefault();
        public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
        {
            AppleNotifications.GetService();
            return true;
        }
        public override UISceneConfiguration GetConfiguration(UIApplication application, UISceneSession connectingSceneSession, UISceneConnectionOptions options) => new("WindEngine", connectingSceneSession.Role)
        {
            SceneType = typeof(UIWindowScene),
            DelegateType = typeof(IOSSceneDelegate)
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

            IOSInputSource input = new();
            IOSNativeTextInputHandler textInput = new();
            try
            {
                controller = new IOSGameViewController(input, textInput);
                gameWindow = new UIWindow(scene);
                host = new IOSHost(gameWindow, controller, input, textInput, CreateApp, HostOptions, CreateGraphicsDrivers(), CreateRegistry(), CreateMusicDecoders());
                host.ExitRequested += OnExitRequested;
                controller.AttachApplication(host);
                gameWindow.RootViewController = controller;
                gameWindow.MakeKeyAndVisible();
                return gameWindow;
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, ReleaseScene);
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

        private void ReleaseScene()
        {
            var currentHost = host;
            var currentController = controller;
            var currentWindow = gameWindow;
            host = null;
            controller = null;
            gameWindow = null;
            DisposalBatch.DisposeAll(currentHost, currentController, currentWindow);
        }

        protected override void Dispose(bool disposing)
        {
            try { if (disposing) ReleaseScene(); }
            finally { base.Dispose(disposing); }
        }
    }
}
