using WindEngine.Video.Managed;
using WindEngine.App;
using WindEngine.Diagnostics;
using WindEngine.Input;
using WindEngine.Resources;
using WindEngine.Display;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.UI.Containers;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;

namespace WindEngine.Samples.UiGallery
{
    public sealed class GalleryApp(AppHostServices host, string initialDemo = null,
        Action<string> demoSelected = null, int frameLimit = 0,
        Func<CancellationToken, Task<IDisposable>> prepareVideoBundle = null) : Application(host)
    {
        internal Func<CancellationToken, Task<IDisposable>> PrepareVideoBundle { get; } = prepareVideoBundle;
        internal static readonly Color Background = GalleryStyle.Background;
        private UiSafeAreaNode safeArea;
        private GalleryView view;
        private GalleryDemos demos;
        private GalleryDemo activeDemo;
        private (string Id, bool Selected, bool Reset)? requestedDemo;
        private int frames;
        private bool profilerHeld, baselineHeld;
        private ResourceDiagnosticsLevel originalLevel;

        protected override ScreenScaleOptions ChooseScreenScale(int drawableWidth, int drawableHeight)
        {
            float designWidth = drawableWidth < drawableHeight ? 390f : 1280f;
            return new(ScreenScaleMode.Fixed, FixedScale: Math.Clamp(drawableWidth / designWidth, 1f, 2f));
        }

        protected override void OnInitialize()
        {
            RunWhenInactive = true;
            Input.EventReceived += OnDiagnosticsKey;
            Resources.MountAssetCatalog("ui.gallery", "UiGallery.catalog");
            Resources.MountAssetCatalog("ui.gallery.media", "UiGallery.Media.catalog");
            Resources.MountAssetCatalog("ui.gallery.models", "UiGallery.Models.catalog");
            if (Render.GraphicsDriver is IStaticMeshDevice)
                StaticModelModule.Register(this);
            if (Render.GraphicsDriver is ISkinnedMeshDevice or IDynamicMeshDevice)
                SkinnedModelModule.Register(this);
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
                {
                    view.CloseCatalog();
                    demoSelected?.Invoke(next?.Id ?? GalleryCatalog.HomeId);
                }
            }

            view.Update(elapsed.TotalSeconds);
            RunDemo(() => demos.Update(elapsed.TotalSeconds));
        }

        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
            graphics.Clear(Background);
            RunDemo(demos.Draw);
            if (frameLimit > 0 && ++frames >= frameLimit)
                RequestExit();
        }

        protected override void OnResize() => LayoutGallery();

        protected override void OnSafeAreaChanged() => LayoutGallery();

        private void OnDiagnosticsKey(InputEvent input)
        {
            if (input.Kind == InputEventKind.Reset) profilerHeld = baselineHeld = false;
            if (input.Kind != InputEventKind.Keyboard || input.KeyboardState is not { } keys) return;
            bool cycle = !keys.IsKeyUp(KeyCode.F8), mark = !keys.IsKeyUp(KeyCode.F9);
            if (cycle && !profilerHeld && !input.HandledByUI)
            {
                if (!Diagnostics.Enabled)
                {
                    originalLevel = Resources.DiagnosticsLevel;
                    Resources.DiagnosticsLevel = ResourceDiagnosticsLevel.Detailed;
                    Diagnostics.Page = DiagnosticsPage.Overview;
                }
                else if (Diagnostics.Page == DiagnosticsPage.Leases)
                {
                    Diagnostics.Enabled = false;
                    Diagnostics.Baseline = null;
                    Resources.DiagnosticsLevel = originalLevel;
                }
                else Diagnostics.Page++;
            }
            if (mark && !baselineHeld && Diagnostics.Enabled && !input.HandledByUI)
            {
                Diagnostics.Baseline = Diagnostics.Baseline == null ? Diagnostics.CaptureSnapshot() : null;
                Diagnostics.Page = DiagnosticsPage.Resources;
            }
            (profilerHeld, baselineHeld) = (cycle, mark);
        }

        protected override void OnDispose()
        {
            Input.EventReceived -= OnDiagnosticsKey;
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
            if (pageChanged || demo == null)
            {
                view.Show(demo);
                LayoutGallery();
            }
            else
                view.ClearPreviews();

            demos.Reset();
            RunDemo(() =>
            {
                if (view.Preview is { } preview)
                {
                    var content = preview.Content.Add(new UiPanelNode { Layout = UiLayoutSpec.Fill() });
                    if (preview.Lab is { } lab)
                        demos.GraphicsPreview(content, lab, () => view.ExampleIndex);
                    else
                        demos.Build(content, demo.Id);
                }
            });
        }

        private void RunDemo(Action action)
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                if (frameLimit > 0)
                    throw;

                view.ClearPreviews();
                demos.Reset();
                view.ShowError(error.Message);
                Console.Error.WriteLine(error);
            }
        }
    }
}
