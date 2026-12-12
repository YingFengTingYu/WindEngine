using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine;
using WindEngine.Fonts;

namespace WindEngine.Samples
{
    public sealed class HelloApp : Application
    {
        private Font font;
        public HelloApp(AppHostServices services) : base(services)
        {
        }

        protected override void OnInitialize() => this.font = Fonts.Create(32);
        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
            graphics.Clear(new Color(25, 38, 60));
            graphics.SetFont(this.font);
            graphics.SetColor(Color.White);
            graphics.DrawString("WindEngine · 中文 日本語 한국어 Ω 😀", 40, 100);
        }

        protected override void OnDispose() => this.font?.Dispose();
    }
}
