using WindEngine.App;
using WindEngine.Graphics.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Platforms.OpenHarmony;

namespace Hello.OpenHarmony
{
    public static class Entry
    {
        [UnmanagedCallersOnly(EntryPoint = "wind_oh_initialize", CallConvs = [typeof(CallConvCdecl)])]
        public static nint Initialize(nint environment, nint exports) => OpenHarmonyModule.Initialize(environment, exports, services => new HelloApp(services));
    }

    internal sealed class HelloApp : Application
    {
        private Font font;
        public HelloApp(AppHostServices services) : base(services)
        {
        }

        protected override void OnInitialize()
        {
            font = Fonts.Create(32);
        }

        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
            graphics.SetColor(new Color(25, 38, 60));
            graphics.FillRect(0, 0, 1280, 720);
            graphics.SetColor(new Color(245, 245, 255));
            graphics.SetFont(font);
            graphics.DrawString("WindEngine · OpenHarmony · 中文 日本語 한국어 Ω 😀", 40, 100);
        }

        protected override void OnDispose()
        {
            font?.Dispose();
        }
    }
}
