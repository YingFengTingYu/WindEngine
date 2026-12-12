using WindEngine.App;
using WindEngine.Graphics.Drawing;
using Android.App;
using Android.Content.PM;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Platforms.Android;

namespace Hello.Android
{
    [Activity(Label = "WindEngine", MainLauncher = true, Exported = true, Theme = "@android:style/Theme.DeviceDefault.NoActionBar.Fullscreen", ScreenOrientation = ScreenOrientation.SensorLandscape, ConfigurationChanges = ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard | ConfigChanges.Navigation | ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.Density)]
    public sealed class MainActivity : EngineActivity
    {
        protected override WindEngine.App.Application CreateApp(AppHostServices services) => new HelloApp(services);
    }

    internal sealed class HelloApp : WindEngine.App.Application
    {
        private Font font;
        public HelloApp(AppHostServices host) : base(host)
        {
        }

        protected override void OnInitialize() => font = Fonts.Create(32);
        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
            graphics.Clear(new Color(19, 26, 42));
            graphics.SetFont(font);
            graphics.SetColor(Color.White);
            graphics.DrawString("WindEngine · Android · .NET 10", 48, 96);
            graphics.DrawString("Noto：中文 日本語 한글 😀", 48, 160);
        }
    }
}
