using WindEngine.Animation;
using WindEngine.Graphics.Drawing;
using WindEngine.Fonts;
using WindEngine.Text;
using static WindEngine.Samples.UiGallery.GraphicsLabFrame;

namespace WindEngine.Samples.UiGallery;

internal sealed partial record GraphicsLab
{
    private static GraphicsLab Text() => new("graphics-text", "文字、排版与测量", "画基线文字、横排和竖排布局，比较测量、换行及颜色标记。",
    [
        Example(nameof(DrawingContext.DrawString), "横向基线起点", (g, frame) =>
            g.DrawString("Signal · 信标", 18 + (int)(frame.Amount * 240), 106)),
        Example(nameof(DrawingContext.DrawStringF), "基线高度（含小数）", (g, frame) =>
            g.DrawStringF("Signal · 信标", 53.5f, 35.25f + frame.Amount * 148)),
        Example(nameof(DrawingContext.DrawStringMatrix), "文字旋转", (g, frame) =>
        {
            var matrix = Transform2D.Identity;
            matrix.RotateRad(frame.Radians * .45f);
            matrix.Translate(145, 120);
            g.DrawStringMatrix("WindEngine", matrix, frame.Font, Mint);
        }),
        Example("DrawText · 横排", "布局宽度", (g, frame) =>
        {
            float width = 92 + frame.Amount * 290;
            var layout = frame.Font.LayoutText(Paragraph, width, maxLines: 5, trimming: TextTrimming.Ellipsis);
            g.DrawText(layout, 38, 26);
        }),
        Example("DrawText · 竖排", "竖排列高", (g, frame) =>
        {
            var layout = frame.Font.LayoutVerticalText("信標已就位。風從北方來。", 52 + frame.Amount * 146);
            g.DrawText(layout, 40, 14);
        }),
        Example(nameof(DrawingContext.DrawTextFragment), "单个文字片段的偏移", (g, frame) =>
        {
            g.DrawTextFragment(new TextFragment("起点", 0), 48, 105);
            g.Color = Gold;
            g.DrawTextFragment(new TextFragment("文字片段", 55 + frame.Amount * 230), 48, 105);
        }),
        Example(nameof(DrawingContext.WriteString), "文本区域宽度", (g, frame) =>
        {
            int width = 145 + (int)(frame.Amount * 275);
            g.DrawRect(new Rect(22, 62, width, 51));
            g.WriteString("居中 ^FFBF5B^ 信标 ^oldclr^", 22, 96, width, justification: 0);
        }),
        Example(nameof(DrawingContext.DrawStringColor), "水平位置", (g, frame) =>
            g.DrawStringColor("准备好 ^FFBF5B^发送^oldclr^ 信号", 18 + (int)(frame.Amount * 218), 106)),
        Example(nameof(DrawingContext.WriteWordWrapped), "段落宽度", (g, frame) =>
            g.WriteWordWrapped(new Rect(26, 22, 105 + (int)(frame.Amount * 305), 182), Paragraph)),
        Example(nameof(DrawingContext.DrawStringWordWrapped), "段落宽度", (g, frame) =>
            g.DrawStringWordWrapped(Paragraph, 26, 53, 105 + (int)(frame.Amount * 305))),
        Example(nameof(DrawingContext.GetWordWrappedHeight), "测量区域宽度", (g, frame) =>
        {
            int width = 120 + (int)(frame.Amount * 300);
            int height = g.GetWordWrappedHeight(width, Paragraph);
            g.DrawRect(new Rect(20, 18, width, height));
            g.WriteWordWrapped(new Rect(20, 18, width, height), Paragraph);
            g.Font = frame.SmallFont;
            g.DrawString($"{width} × {height} px", 24, 217);
        })
    ]);

    private static GraphicsLab State() => new("graphics-state", "颜色、混合与状态", "比较图像着色、混合方式、采样选项和状态恢复。",
    [
        Example("SetColor / GetColor", "绿色分量", (g, frame) =>
        {
            g.Color = new Color(54, 50 + (int)(frame.Amount * 205), 186);
            g.FillRect(frame.Centered(240, 124));
            var selected = g.Color;
            g.Color = Color.White;
            g.DrawString($"RGB {selected.Red}, {selected.Green}, {selected.Blue}", 153, 126);
        }),
        Example("SetFont / GetFont", "右半段使用大号字体", (g, frame) =>
        {
            g.Font = frame.Amount >= .5f ? frame.Font : frame.SmallFont;
            Font chosen = g.Font;
            g.DrawString($"当前字体行高 {chosen.GetLineSpacing()}", 98, 123);
        }),
        Example("SetDrawMode / GetDrawMode", "依次切换五种混合模式", (g, frame) =>
        {
            int index = Math.Min(4, (int)(frame.Amount * 5));
            g.Color = new Color(34, 110, 231, 210);
            g.FillRect(100, 36, 210, 130);
            g.DrawMode = (DrawMode)index;
            g.Color = new Color(244, 131, 47, 175);
            g.FillRect(170, 61, 210, 130);
            DrawMode mode = g.DrawMode;
            g.DrawMode = DrawMode.Normal;
            g.Color = Color.White;
            g.DrawString(mode.ToString(), 32, 221);
        }),
        Example("SetColorizeImages / GetColorizeImages", "右半段启用贴图染色", (g, frame) =>
        {
            g.Color = Gold;
            g.ColorizeImages = frame.Amount >= .5f;
            g.DrawImage(frame.Sprite, frame.Centered(132, 169), frame.SpriteSource);
            if (g.ColorizeImages)
                g.DrawString("Tint", 22, 38);
        }),
        Example("SetFastStretch / GetFastStretch", "切换快速拉伸", (g, frame) =>
        {
            g.FastStretch = frame.Amount >= .5f;
            g.DrawImage(frame.Texture, new Rect(98, 28, 284, 170), new Rect(23, 22, 10, 10));
            g.DrawString($"FastStretch = {g.FastStretch}", 22, 222);
        }),
        Example("SetLinearBlend / GetLinearBlend", "切换矩阵贴图的线性采样", (g, frame) =>
        {
            g.LinearBlend = frame.Amount >= .5f;
            var matrix = Transform2D.Identity;
            matrix.Scale(17, 17);
            g.DrawImageTransformHelper(frame.Texture, ref matrix, new Rect(23, 22, 10, 10), MidX, MidY, g.LinearBlend);
            g.DrawString($"LinearBlend = {g.LinearBlend}", 22, 222);
        }),
        Example("PushState / PopState", "栈内水平偏移", (g, frame) =>
        {
            g.PushState();
            try
            {
                g.Translate(frame.Amount * 220, 0f);
                g.Color = Gold;
                g.FillRect(48, 45, 124, 55);
            }
            finally { g.PopState(); }
            g.FillRect(48, 130, 124, 55);
        }),
        Example("PushColorMult / PopColorMult", "栈内颜色乘数", (g, frame) =>
        {
            g.Color = new Color(255, (int)(frame.Amount * 255), 150);
            g.PushColorMult();
            try
            {
                g.Color = Color.White;
                g.FillRect(52, 66, 158, 106);
            }
            finally { g.PopColorMult(); }
            g.FillRect(270, 66, 158, 106);
        })
    ]);

    private static GraphicsLab Clipping() => new("graphics-clipping", "裁剪区域", "比较矩形裁剪和形状遮罩，沿曲线路径移动聚光灯。",
    [
        Example(nameof(DrawingContext.SetClipRect), "裁剪框水平位置", (g, frame) =>
        {
            var clip = new Rect(26 + (int)(frame.Amount * 245), 41, 170, 141);
            g.DrawRect(clip);
            g.SetClipRect(clip);
            g.DrawImage(frame.Texture, 55, 75, 370, 88);
        }),
        Example(nameof(DrawingContext.ClipRect), "第二个裁剪框水平位置", (g, frame) =>
        {
            var first = new Rect(123, 20, 222, 181);
            var second = new Rect(20 + (int)(frame.Amount * 267), 60, 170, 140);
            g.Color = Mint;
            g.DrawRect(first);
            g.Color = Gold;
            g.DrawRect(second);
            g.SetClipRect(first);
            g.ClipRect(second);
            g.DrawImage(frame.Texture, 42, 51, 386, 135);
        }),
        Example(nameof(DrawingContext.ClearClipRect), "右半段解除裁剪", (g, frame) =>
        {
            var clip = new Rect(145, 45, 190, 104);
            g.DrawRect(clip);
            g.SetClipRect(clip);
            if (frame.Amount >= .5f)
                g.ClearClipRect();
            g.DrawImage(frame.Texture, 48, 67, 385, 68);
        }),
        Example(nameof(DrawingContext.PushMask), "聚光灯沿路径移动的距离", (g, frame) =>
        {
            var path = new Path2D().MoveTo(65, 146).CubicTo(145, -25, 335, 255, 415, 84);
            var p = path.GetPointAtDistance(frame.Amount * path.Length);
            var panel = frame.Centered(438, 202);
            using (g.PushMask(Mask.RoundedRectangle(panel, 22)))
            {
                g.DrawImage(frame.Texture, panel, new Rect(0, 0, frame.Texture.Width, frame.Texture.Height));
                g.DrawImage(frame.Sprite, frame.Centered(125, 158), frame.SpriteSource);
                using (g.PushMask(Mask.Circle(0, 0, 61).Inverted(), p.X, p.Y))
                {
                    g.Color = new Color(5, 14, 29, 199);
                    g.FillRect(panel);
                }
                g.Color = Gold;
                for (int i = 0; i <= 24; i++)
                {
                    var dot = path.GetPointAtDistance(path.Length * i / 24);
                    g.FillRect((int)dot.X - 1, (int)dot.Y - 1, 3, 3);
                }
            }
        })
    ]);
}
