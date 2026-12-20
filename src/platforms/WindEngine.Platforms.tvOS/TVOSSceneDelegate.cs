using Foundation;
using UIKit;

namespace WindEngine.Platforms.tvOS
{
    [Register("WindEngineTVOSSceneDelegate")]
    public sealed class TVOSSceneDelegate : UIWindowSceneDelegate
    {
        private TVOSAppDelegate owner;
        public override UIWindow? Window { get; set; }

        public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions options)
        {
            owner = UIApplication.SharedApplication.Delegate as TVOSAppDelegate ?? throw new InvalidOperationException("Use an TVOSAppDelegate as the application delegate.");
            if (scene is UIWindowScene windowScene)
            {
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
