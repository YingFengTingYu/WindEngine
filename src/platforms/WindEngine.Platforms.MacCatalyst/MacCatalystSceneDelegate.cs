using WindEngine.Platforms.MacCatalyst.Platform;
using Foundation;
using UIKit;

namespace WindEngine.Platforms.MacCatalyst
{
    [Register("WindEngineMacCatalystSceneDelegate")]
    public sealed class MacCatalystSceneDelegate : UIWindowSceneDelegate
    {
        private MacCatalystAppDelegate owner;
        public override UIWindow? Window { get; set; }

        public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions options)
        {
            owner = UIApplication.SharedApplication.Delegate as MacCatalystAppDelegate ?? throw new InvalidOperationException("Use an MacCatalystAppDelegate as the application delegate.");
            if (scene is UIWindowScene windowScene)
            {
                AppleNotifications.Activate(options.NotificationResponse);
                Window = owner.ConnectScene(windowScene);
            }
        }

        public override void DidBecomeActive(UIScene scene) => owner.SetSceneActive(scene, true);
        public override void WillResignActive(UIScene scene) => owner.SetSceneActive(scene, false);
        public override void DidEnterBackground(UIScene scene) => owner.EnterSceneBackground(scene);
        public override void DidDisconnect(UIScene scene)
        {
            owner.DisconnectScene(scene);
            Window = null;
        }
    }
}
