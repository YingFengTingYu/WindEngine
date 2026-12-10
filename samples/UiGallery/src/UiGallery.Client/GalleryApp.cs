using WindEngine.UI;

namespace WindEngine.Samples.UiGallery
{
    public sealed class GalleryApp(AppHostServices host, string initialDemo = null,
        Action<string> demoSelected = null, int frameLimit = 0) : App(host)
    {
        internal static readonly Color Background = new(16, 23, 34);
        private static readonly ScreenScaleOptions GalleryScale = new(ScreenScaleMode.Fixed, FixedScale: 2f);
        private UiSafeAreaNode safeArea;
        private GalleryView view;
        private GalleryDemos demos;
        private GalleryDemo activeDemo;
        private (string Id, bool Selected, bool Reset)? requestedDemo;
        private int frames;

        protected override ScreenScaleOptions ChooseScreenScale(int drawableWidth, int drawableHeight) => GalleryScale;

        protected override void OnInitialize()
        {
            RunWhenInactive = true;
            Resources.MountAssetCatalog("ui.gallery", "UiGallery.catalog");
            Videos.Backend = new ManagedVideoBackend();
            demos = new GalleryDemos(this);
            safeArea = UI.ScreenRoot.RootNode.Add(new UiSafeAreaNode());
            view = safeArea.Add(new GalleryView(this, SelectDemo,
                () => requestedDemo = (activeDemo.Id, false, true)));
            ShowDemo(GalleryCatalog.Find(initialDemo));
        }

        public void RequestDemo(string id) => requestedDemo = (id, false, false);

        internal void SelectDemo(string id) => requestedDemo = (id, true, false);

        internal void Report(string control, string value) => view.Report(control, value);

        protected override void OnUpdate(TimeSpan elapsed)
        {
            if (requestedDemo is { } request)
            {
                requestedDemo = null;
                GalleryDemo next = GalleryCatalog.Find(request.Id);
                if (request.Reset || next != activeDemo)
                    ShowDemo(next);

                if (request.Selected)
                    demoSelected?.Invoke(next?.Id ?? GalleryCatalog.HomeId);
            }

            demos.Update(elapsed.TotalSeconds);
        }

        protected override void OnDraw(Graphics graphics, double interpolation)
        {
            graphics.Clear(Background);
            if (frameLimit > 0 && ++frames >= frameLimit)
                RequestExit();
        }

        protected override void OnResize() => LayoutGallery();

        protected override void OnSafeAreaChanged() => LayoutGallery();

        protected override void OnDispose()
        {
            safeArea?.ClearChildren();
            demos?.Dispose();
        }

        private void LayoutGallery()
        {
            UiRect bounds = UI.Services.SafeAreaBounds;
            view?.Resize(bounds.Width, bounds.Height);
        }

        private void ShowDemo(GalleryDemo demo)
        {
            bool pageChanged = activeDemo != demo;
            activeDemo = demo;
            view.Show(demo);
            if (pageChanged || demo == null)
                LayoutGallery();
            demos.Reset();
            if (demo == null)
                return;

            var content = view.Preview.Add(new UiPanelNode { Layout = UiLayoutSpec.Fill() });
            try
            {
                demos.Build(content, demo.Id);
            }
            catch (Exception error)
            {
                if (frameLimit > 0)
                    throw;

                content.ClearChildren();
                view.ShowError(error.Message);
                Console.Error.WriteLine(error);
            }
        }
    }
}
