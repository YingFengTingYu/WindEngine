using WindEngine.Fonts;
using WindEngine.Graphics.Drawing;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;
using static WindEngine.Samples.UiGallery.GalleryStyle;

namespace WindEngine.Samples.UiGallery;

// The opening illustration is itself a small DrawingContext scene.
internal sealed class GalleryHome : UiPanelNode
{
    private readonly UiPanelNode hero;
    private readonly UiLabelNode intro;
    private readonly UiLabelNode featured;
    private readonly UiLabelNode reference;
    private readonly UiButtonNode[] cards;
    private readonly UiButtonNode[] links;
    private readonly BeaconSky sky;

    internal GalleryHome(GalleryApp app, Action<string> select, Font body, Font detail, Font heading)
    {
        hero = Add(new UiPanelNode { FillColor = new(0x142934) });
        sky = hero.Add(new BeaconSky { Layout = UiLayoutSpec.Fill() });
        Label(hero, "BEACON   /   01", detail, Accent, UiLayoutSpec.Top(26, 21, 8, 26));
        Label(hero, "让信标动起来", app.Fonts.Create(32), Ink, UiLayoutSpec.Top(24, 50, 8, 50));
        intro = Label(hero, "从一个可移动的角色开始，学会输入、更新与绘制。", body, Ink,
            UiLayoutSpec.Top(26, 104, 10, 32));
        var play = ActionButton(hero, "运行 2D 示例  →", detail, UiLayoutSpec.Absolute(26, 159, 150, 42), () => select("start-2d"));
        play.NormalColor = Accent;
        play.HoverColor = new(0x99f9dd);
        play.PressedColor = new(0x46c1a9);
        play.TextColor = Inset;
        play.FocusColor = Ink;
        featured = Label(this, "动手实验", heading, Ink, new());
        reference = Label(this, "开发手册", heading, Ink, new());
        cards =
        [
            Card("graphics-images", "精灵与贴图", "裁切、旋转与九宫格", Accent, 0),
            Card("models", "3D 模型", "对比网格与蒙皮动画", new(0xb6a5ff), 1),
            Card("ui", "交互界面", "用按钮驱动计数面板", new(0xffb980), 2),
#if WIND_GALLERY_SPINE
            Card("spine", "Spine 动画", "切换待机与弹跳动作", new(0x91caff), 3),
#else
            Card("animation", "序列帧动画", "调节帧率与逐帧播放", new(0x91caff), 3),
#endif
            Card("particles", "粒子系统", "控制发射与消散", new(0xff9d9b), 4),
            Card("audio", "声音与音乐", "试听声像与音量变化", new(0xe4d483), 5)
        ];
        links = new[] { "development", "graphics-api", "ui-api", "platforms" }.Select(Link).ToArray();

        UiButtonNode Link(string id) => ActionButton(this, GalleryCatalog.Find(id).Title, detail, new(), () => select(id));

        UiButtonNode Card(string id, string title, string description, Color tint, int symbol)
        {
            var card = ActionButton(this, "", detail, new(), () => select(id));
            card.AccessibleName = title;
            card.AccessibleDescription = description;
            card.NormalColor = Surface;
            card.Add(new Symbol(symbol, tint) { Layout = UiLayoutSpec.Absolute(16, 25, 40, 40) });
            Label(card, title, body, Ink, UiLayoutSpec.Top(72, 14, 16, 30));
            Label(card, description, detail, Muted, UiLayoutSpec.Top(72, 47, 8, 26));
            return card;
        }
    }

    internal void Resize(float width)
    {
        const int gap = 12;
        bool narrow = width < 570;
        int columns = narrow ? 1 : width < 810 ? 2 : 3;
        intro.Visible = width >= 640;
        hero.Layout = UiLayoutSpec.Top(0, 0, 0, 226);
        featured.Layout = UiLayoutSpec.Top(0, 244, 0, 36);
        float bottom = Grid(cards, 292, columns, 90);
        reference.Layout = UiLayoutSpec.Top(0, bottom + 8, 0, 36);
        bottom = Grid(links, bottom + 56, width < 450 ? 1 : width < 900 ? 2 : 4, 44);
        Layout = UiLayoutSpec.Absolute(0, 0, width, bottom + 18);

        float Grid(UiButtonNode[] items, float top, int count, int height)
        {
            float cell = (width + gap) / count;
            for (int i = 0; i < items.Length; i++)
                items[i].Layout = UiLayoutSpec.Absolute(i % count * cell, top + i / count * (height + gap), cell - gap, height);
            return top + (items.Length + count - 1) / count * (height + gap);
        }
    }

    internal void Update(double seconds) => sky.Time = (sky.Time + seconds) % (Math.PI * 20);

    private sealed class Symbol(int kind, Color tint) : UiNode
    {
        protected override void DrawSelf(DrawingContext g)
        {
            Rect box = GetAbsoluteBounds().ToRect();
            void Line(int x, int y, int a, int b) => g.DrawLine(box.X + x, box.Y + y, box.X + a, box.Y + b);
            void Fill(int x, int y, int w, int h) => g.FillRect(box.X + x, box.Y + y, w, h);
            void Frame(int x, int y, int w, int h) => g.DrawRect(new Rect(box.X + x, box.Y + y, w, h));
            g.SetColor(tint);
            switch (kind)
            {
                case 0:
                    Frame(2, 9, 30, 26); Line(8, 4, 37, 4); Line(37, 4, 37, 29);
                    Line(3, 29, 12, 19); Line(12, 19, 24, 34); Fill(22, 14, 5, 5);
                    break;
                case 1:
                    Line(20, 1, 37, 10); Line(37, 10, 37, 30); Line(37, 30, 20, 39);
                    Line(20, 39, 3, 30); Line(3, 30, 3, 10); Line(3, 10, 20, 1);
                    Line(3, 10, 20, 19); Line(20, 19, 37, 10); Line(20, 19, 20, 39);
                    break;
                case 2:
                    Frame(2, 5, 36, 30); Fill(3, 6, 34, 6); Frame(7, 17, 10, 13); Fill(22, 17, 11, 2); Fill(22, 23, 8, 2);
                    break;
                case 3:
                    Line(5, 33, 15, 10); Line(15, 10, 30, 22); Line(30, 22, 36, 4);
                    Fill(2, 30, 7, 7); Fill(12, 7, 7, 7); Fill(27, 19, 7, 7); Fill(34, 2, 5, 5);
                    break;
                case 4:
                    Line(15, 6, 15, 34); Line(1, 20, 29, 20); Fill(12, 17, 7, 7);
                    Fill(29, 3, 4, 4); Fill(33, 29, 5, 5); Fill(5, 32, 3, 3); Fill(23, 10, 3, 3);
                    break;
                default:
                    for (int i = 0; i < 7; i++)
                    {
                        int h = 4 + (i * 5) % 13;
                        Fill(1 + i * 6, 20 - h, 3, 2 * h);
                    }
                    break;
            }
        }
    }

    private sealed class BeaconSky : UiNode
    {
        internal double Time;
        private readonly Point[] triangle = new Point[3];

        protected override void DrawSelf(DrawingContext g)
        {
            Rect box = GetAbsoluteBounds().ToRect();
            int w = box.Width, x = w - Math.Min(210, w / 5), y = 83 + (int)(5 * Math.Sin(Time * 2));
            using var scope = g.Borrow();
            g = scope.Graphics;
            g.ClipRect(box);
            g.Translate(box.X, box.Y);
            void Tri(int color, int ax, int ay, int bx, int by, int cx, int cy)
            {
                triangle[0] = new(ax, ay);
                triangle[1] = new(bx, by);
                triangle[2] = new(cx, cy);
                g.SetColor(new Color(color));
                g.PolyFill(triangle, 3, false);
            }
            for (int i = 0; i < 24; i++)
            {
                g.SetColor(new Color(24 + i, 51 + 2 * i, 71 + 2 * i));
                g.FillRect(x - 360, i * 10, 620, 10);
            }
            Tri(0x142934, x - 360, 0, x - 152, 0, x - 360, 226);
            for (int i = 0; i < 40; i++)
            {
                int a = x + i * 47 % 386 - 183, b = i * 83 % 134 + 5;
                g.SetColor(new Color(0x99fff1, 110 + (int)(86 * Math.Sin(i + Time * 2))));
                g.FillRect(a, b, i % 5 == 0 ? 3 : 1, 2);
            }
            Tri(0x1b3849, x - 360, 226, x - 224, 130, x - 77, 226);
            Tri(0x24516a, x - 290, 220, x - 128, 116, x + 50, 225);
            Tri(0x39748a, x - 128, 116, x - 98, 186, x + 50, 225);
            Tri(0x215469, x + 12, 218, x + 175, 82, x + 340, 220);
            Tri(0x4c8595, x + 175, 82, x + 140, 148, x + 42, 193);
            Tri(0x10212f, x - 360, 228, x + 90, 146, w + 210, 228);
            Tri(0x192e40, x - 130, 227, x, 142, x + 130, 227);
            Tri(0x315967, x - 107, 210, x, 142, x - 14, 169);
            for (int i = 0; i < 4; i++)
            {
                g.SetColor(new Color(0x7affed, 55 - i * 12));
                g.FillRect(x - 4 - i * 5, y + 15, 8 + i * 10, 143 - y);
            }
            g.SetColor(Accent);
            g.FillRect(x - 22, 151, 44, 3);
            for (int i = 0; i < 2; i++)
            {
                double t = (Time * .6 + i * .5) % 1;
                int r = 28 + (int)(76 * t);
                g.SetColor(new Color(0x8cfff3, (int)(200 * (1 - t))));
                g.DrawLine(x - r, 152, x, 152 - r / 4);
                g.DrawLine(x, 152 - r / 4, x + r, 152);
                g.DrawLine(x + r, 152, x, 152 + r / 4);
                g.DrawLine(x, 152 + r / 4, x - r, 152);
            }
            Tri(0xaaffeb, x, y - 40, x - 28, y, x, y + 9);
            Tri(0x42eacc, x, y - 40, x, y + 9, x + 28, y);
            Tri(0x20aaab, x, y + 39, x, y + 9, x - 28, y);
            Tri(0x137e91, x, y + 39, x + 28, y, x, y + 9);
        }
    }
}
