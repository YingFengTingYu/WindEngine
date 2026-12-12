using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Platforms.iOS.Legacy;

namespace Hello.iOS.Legacy
{
    internal static class Program
    {
        private static int Main()
        {
            using LegacyIOSHost host = new(services => new HelloApp(services));
            return host.Run();
        }
    }

    internal sealed class HelloApp : Application
    {
        private Font font;
        public HelloApp(AppHostServices services) : base(services)
        {
        }

        protected override void OnInitialize() => font = Fonts.Create(32);
        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
            graphics.SetColor(new Color(25, 38, 60));
            graphics.FillRect(0, 0, 1280, 720);
            graphics.SetFont(font);
            graphics.SetColor(new Color(255, 255, 255));
            graphics.DrawString("WindEngine · iOS Legacy · 中文 日本語 한국어 Ω 😀", 40, 100);
        }

        protected override void OnDispose() => font?.Dispose();
    }
}
