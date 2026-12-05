using WindEngine.UI;

namespace WindEngine.Samples.UiGallery
{
    internal sealed class GalleryApp(AppHostServices host) : App(host)
    {
        private UiSafeAreaNode gallery;
        private GalleryDemos demos;
        private string requestedDemo;

        protected override void OnInitialize()
        {
            RunWhenInactive = true;
            Resources.MountAssetCatalog("ui.gallery", "UiGallery.catalog");
            Videos.Backend = new ManagedVideoBackend();
            demos = new GalleryDemos(this);
            gallery = UI.ScreenRoot.RootNode.Add(new UiSafeAreaNode());
            global::GalleryExports.App = this;
        }

        internal void RequestDemo(string id) => requestedDemo = id;

        protected override void OnUpdate(TimeSpan elapsed)
        {
            if (requestedDemo != null)
            {
                string next = requestedDemo;
                requestedDemo = null;
                gallery.ClearChildren();
                try
                {
                    gallery.Add(demos.Build(next));
                }
                catch (Exception error)
                {
                    global::GalleryExports.Report("演示加载失败", error.Message);
                }

                global::GalleryExports.Ready(next);
            }

            demos.Update(elapsed.TotalSeconds);
        }

        protected override void OnDraw(Graphics graphics, double interpolation) => graphics.Clear(new Color(16, 23, 34));

        protected override void OnDispose()
        {
            global::GalleryExports.App = null;
            gallery?.ClearChildren();
            demos?.Dispose();
        }
    }
}
