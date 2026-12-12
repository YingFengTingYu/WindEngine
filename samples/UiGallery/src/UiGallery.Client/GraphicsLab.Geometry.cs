using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using static WindEngine.Samples.UiGallery.GraphicsLabFrame;

namespace WindEngine.Samples.UiGallery;

internal sealed partial record GraphicsLab
{
    private static GraphicsLab Shapes() => new("graphics-shapes", "图元与清除", "填充矩形、画边框和多边形，比较区域清除与整面清屏。",
    [
        Example(nameof(DrawingContext.FillRect), "矩形宽度", (g, frame) =>
            g.FillRect(frame.Centered(40 + (int)(frame.Amount * 310), 92))),
        Example(nameof(DrawingContext.DrawRect), "矩形宽度", (g, frame) =>
        {
            var rectangle = frame.Centered(40 + (int)(frame.Amount * 310), 92);
            g.SetColor(new Color(42, 96, 91));
            g.FillRect(rectangle);
            g.SetColor(Gold);
            g.DrawRect(rectangle);
        }),
        Example(nameof(DrawingContext.DrawRectInside), "矩形宽度", (g, frame) =>
        {
            var rectangle = frame.Centered(40 + (int)(frame.Amount * 310), 92);
            g.SetColor(new Color(42, 96, 91));
            g.FillRect(rectangle);
            g.SetColor(Mint);
            g.DrawRectInside(rectangle);
        }),
        Example(nameof(DrawingContext.DrawLine), "终点高度", (g, frame) =>
            g.DrawLine(50, MidY, Width - 50, 20 + (int)(frame.Amount * 190))),
        Example(nameof(DrawingContext.PolyFill), "顶点凹入程度", (g, frame) =>
        {
            bool convex = frame.Amount < .18f;
            int notch = convex ? 195 : 175 - (int)(frame.Amount * 130);
            Point[] points = [new(70, 35), new(410, 35), new(410, 195), new(MidX, notch), new(70, 195)];
            g.PolyFill(points, points.Length, convex);
        }),
        Example(nameof(DrawingContext.ClearRect), "清除区域宽度", (g, frame) =>
        {
            g.FillRect(frame.Centered(320, 156));
            g.ClearRect(frame.Centered(20 + (int)(frame.Amount * 260), 88));
        }),
        Example(nameof(DrawingContext.Clear), "清屏颜色", (g, frame) =>
            g.Clear(new Color(20, 60 + (int)(frame.Amount * 140), 110)))
    ]);

    private static GraphicsLab Images() => new("graphics-images", "贴图、图集与九宫格", "比较源矩形、目标矩形、翻转、旋转和图集帧。",
    [
        Example("DrawImage · 原始尺寸", "水平位置", (g, frame) =>
            g.DrawImage(frame.Texture, 28 + (int)(frame.Amount * 340), 72)),
        Example("DrawImage · 源区域", "裁切宽度", (g, frame) =>
            g.DrawImage(frame.Texture, 170, 72, new Rect(0, 0, 8 + (int)(frame.Amount * 64), 72))),
        Example("DrawImage · 目标矩形", "目标宽度", (g, frame) =>
            g.DrawImage(frame.Sprite, frame.Centered(40 + (int)(frame.Amount * 290), 180), frame.SpriteSource)),
        Example("DrawImage · 指定宽高", "贴图宽度", (g, frame) =>
            g.DrawImage(frame.Sprite, 80, 24, 40 + (int)(frame.Amount * 300), 180)),
        Example(nameof(DrawingContext.DrawImageF), "水平位置（含小数）", (g, frame) =>
            g.DrawImageF(frame.Texture, 28.25f + frame.Amount * 340, 72.5f)),
        Example(nameof(DrawingContext.DrawImageMirror), "右半段启用水平镜像", (g, frame) =>
            g.DrawImageMirror(frame.Sprite, frame.Centered(142, 180), frame.SpriteSource, mirror: frame.Amount >= .5f)),
        Example(nameof(DrawingContext.DrawImageRotatedF), "旋转角度", (g, frame) =>
            g.DrawImageRotatedF(frame.Texture, 204, 79, frame.Radians)),
        Example(nameof(DrawingContext.DrawImageCel), "图集第 0–3 帧", (g, frame) =>
            g.DrawImageCel(frame.Sheet, frame.Centered(124, 124), Math.Min(3, (int)(frame.Amount * 4)))),
        Example(nameof(DrawingContext.DrawImageBox), "面板宽度", (g, frame) =>
            g.DrawImageBox(frame.Centered(70 + (int)(frame.Amount * 320), 120), frame.Panel))
    ]);

    private static GraphicsLab Transforms() => new("graphics-transforms", "平移、缩放与矩阵", "用坐标偏移、矩阵和变换栈画相同的贴图，比较各方法的坐标和原点。",
    [
        Example(nameof(DrawingContext.Translate), "水平位移", (g, frame) =>
        {
            g.DrawRectInside(new Rect(50, 70, 72, 72));
            g.Translate(frame.Amount * 300, 0f);
            g.DrawImage(frame.Texture, 50, 70);
        }),
        Example(nameof(DrawingContext.SetScale), "缩放倍率", (g, frame) =>
        {
            float scale = .3f + frame.Amount * 2;
            g.SetScale(scale, scale, MidX, MidY);
            g.DrawImage(frame.Texture, MidX - 36, MidY - 36);
        }),
        Example("PushTransform / PopTransform", "场景旋转", (g, frame) =>
        {
            var camera = Transform2D.Identity;
            camera.Translate(-MidX, -MidY);
            camera.RotateRad(frame.Radians);
            camera.Translate(MidX, MidY);
            g.PushTransform(camera);
            try
            {
                g.DrawImage(frame.Texture, MidX - 80, MidY - 36);
                g.DrawImage(frame.Texture, MidX + 8, MidY - 36);
            }
            finally { g.PopTransform(); }
            g.FillRect(MidX - 2, MidY - 2, 4, 4);
        }),
        Example(nameof(DrawingContext.DrawImageMatrix), "旋转角度", (g, frame) =>
        {
            var matrix = Transform2D.Identity;
            matrix.RotateRad(frame.Radians);
            g.DrawImageMatrix(frame.Texture, ref matrix, new Rect(8, 8, 56, 56), MidX, MidY);
        }),
        Example(nameof(DrawingContext.DrawImageTransform), "旋转角度", (g, frame) =>
        {
            var matrix = Transform2D.Identity;
            matrix.Scale(.55f, .55f);
            matrix.RotateRad(frame.Radians);
            g.DrawImageTransform(frame.Sprite, ref matrix, MidX, MidY);
        }),
        Example(nameof(DrawingContext.DrawImageTransformHelper), "旋转角度", (g, frame) =>
        {
            var matrix = Transform2D.Identity;
            matrix.Scale(2, 2);
            matrix.RotateRad(frame.Radians);
            g.DrawImageTransformHelper(frame.Texture, ref matrix, new Rect(8, 8, 56, 56), MidX, MidY, blend: true);
        }),
        Example(nameof(DrawingContext.BltMatrix), "旋转角度", (g, frame) =>
        {
            var matrix = Transform2D.Identity;
            matrix.Scale(1.6f, 1.6f);
            matrix.RotateRad(frame.Radians);
            matrix.Translate(MidX, MidY);
            g.BltMatrix(frame.Texture, ref matrix, FullClip, Color.White, DrawMode.Normal, new Rect(0, 0, 72, 72));
        })
    ]);

    private static GraphicsLab Meshes() => new("graphics-mesh-2d", "贴图三角形与四边形", "用顶点坐标和 UV 控制贴图形状。",
    [
        Example(nameof(DrawingContext.DrawTriangleTex), "上方顶点位置", (g, frame) =>
        {
            var top = new TriVertex(88 + frame.Amount * 284, 23, .5f, 0);
            g.DrawTriangleTex(frame.Texture, top, new TriVertex(90, 201, 0, 1), new TriVertex(390, 201, 1, 1));
        }),
        Example(nameof(DrawingContext.DrawTrianglesTex), "右边顶点位置", (g, frame) =>
        {
            var a = new TriVertex(80, 40, 0, 0);
            var b = new TriVertex(270 + frame.Amount * 130, 40, 1, 0);
            var c = new TriVertex(390, 195, 1, 1);
            var d = new TriVertex(80, 195, 0, 1);
            g.DrawTrianglesTex(frame.Texture, new[] { a, b, c, a, c, d }, 2);
        }),
        Example(nameof(DrawingContext.DrawTexturedQuad), "上边水平偏移", (g, frame) =>
        {
            float offset = (frame.Amount - .5f) * 130;
            TriVertex[] corners = [new(92 + offset, 35, 0, 0), new(388 + offset, 35, 1, 0),
                new(388, 198, 1, 1), new(92, 198, 0, 1)];
            g.DrawTexturedQuad(frame.Texture, corners);
        })
    ]);
}
