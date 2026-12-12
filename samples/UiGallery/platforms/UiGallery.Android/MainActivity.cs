using WindEngine.App;
using Android.App;
using Android.Content.PM;
using WindEngine;
using WindEngine.Platforms.Android;
using WindEngine.Samples.UiGallery;

namespace UiGallery.Android
{
    [Activity(Label = "WindEngine UI Gallery", MainLauncher = true, Exported = true, Theme = "@android:style/Theme.DeviceDefault.NoActionBar.Fullscreen", ScreenOrientation = ScreenOrientation.SensorLandscape, ConfigurationChanges = ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard | ConfigChanges.Navigation | ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.Density)]
    public sealed class MainActivity : EngineActivity
    {
        protected override WindEngine.App.Application CreateApp(AppHostServices services) => new GalleryApp(services);
    }
}
