using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using System;
using WindEngine.UI.Geometry;

namespace WindEngine.UI.Controls
{
    internal static class UiImageDrawing
    {
        public static void DrawImage(DrawingContext g, Image image, Rect? sourceRect, UiRect destination, Color tintColor)
        {
            DrawImageMatrix(g, image, sourceRect, destination, tintColor);
        }

        public static void DrawImageMatrix(DrawingContext g, Image image, Rect? sourceRect, UiRect destination, Color tintColor)
        {
            if (image == null || destination.Width <= 0f || destination.Height <= 0f || tintColor.Alpha <= 0)
            {
                return;
            }

            Rect source = sourceRect ?? new Rect(0, 0, image.Width, image.Height);
            if (source.Width <= 0 || source.Height <= 0)
            {
                return;
            }

            Transform2D transform = Transform2D.Identity;
            transform.M00 = destination.Width / source.Width;
            transform.M11 = destination.Height / source.Height;
            transform.M02 = g.TransX + destination.X + (destination.Width * 0.5f);
            transform.M12 = g.TransY + destination.Y + (destination.Height * 0.5f);
            Color drawColor = tintColor == Color.White && g.GetColorizeImages() ? new Color(g.GetColor()) : tintColor;
            g.BltMatrix(image, ref transform, g.ClippingRectangle, drawColor, g.DrawMode, source);
        }

        public static void FillRectMatrix(DrawingContext g, UiRect destination, Color color)
        {
            DrawImageMatrix(g, g.Context.WhiteImage, null, destination, color);
        }

        public static void DrawNineSlice(DrawingContext g, Image image, Rect? sourceRect, UiRect destination, UiThickness slice, bool drawCenter, Color tintColor)
        {
            if (image == null || destination.Width <= 0f || destination.Height <= 0f || tintColor.Alpha <= 0)
            {
                return;
            }

            Rect source = sourceRect ?? new Rect(0, 0, image.Width, image.Height);
            if (source.Width <= 0 || source.Height <= 0)
            {
                return;
            }

            NineSliceRects rects = CreateNineSliceRects(source, destination, slice);
            if (!rects.IsValid)
            {
                DrawImageMatrix(g, image, source, destination, tintColor);
                return;
            }

            DrawWithTint(g, tintColor, () => DrawNineSliceRects(g, image, rects, drawCenter));
        }

        private static void DrawNineSliceRects(DrawingContext g, Image image, NineSliceRects rects, bool drawCenter)
        {
            DrawPatch(g, image, rects.DestinationTopLeft, rects.SourceTopLeft);
            DrawPatch(g, image, rects.DestinationTop, rects.SourceTop);
            DrawPatch(g, image, rects.DestinationTopRight, rects.SourceTopRight);
            DrawPatch(g, image, rects.DestinationLeft, rects.SourceLeft);
            if (drawCenter)
            {
                DrawPatch(g, image, rects.DestinationCenter, rects.SourceCenter);
            }

            DrawPatch(g, image, rects.DestinationRight, rects.SourceRight);
            DrawPatch(g, image, rects.DestinationBottomLeft, rects.SourceBottomLeft);
            DrawPatch(g, image, rects.DestinationBottom, rects.SourceBottom);
            DrawPatch(g, image, rects.DestinationBottomRight, rects.SourceBottomRight);
        }

        private static NineSliceRects CreateNineSliceRects(Rect source, UiRect destination, UiThickness slice)
        {
            int sourceLeft = GetSliceSize(slice.Left, source.Width / 3);
            int sourceTop = GetSliceSize(slice.Top, source.Height / 3);
            int sourceRight = GetSliceSize(slice.Right, source.Width / 3);
            int sourceBottom = GetSliceSize(slice.Bottom, source.Height / 3);
            ClampPair(ref sourceLeft, ref sourceRight, source.Width - 1);
            ClampPair(ref sourceTop, ref sourceBottom, source.Height - 1);
            int sourceCenterWidth = source.Width - sourceLeft - sourceRight;
            int sourceCenterHeight = source.Height - sourceTop - sourceBottom;
            if (sourceCenterWidth <= 0 || sourceCenterHeight <= 0)
            {
                return NineSliceRects.Invalid;
            }

            float destinationLeft = sourceLeft;
            float destinationTop = sourceTop;
            float destinationRight = sourceRight;
            float destinationBottom = sourceBottom;
            ClampPair(ref destinationLeft, ref destinationRight, destination.Width);
            ClampPair(ref destinationTop, ref destinationBottom, destination.Height);
            float destinationCenterWidth = destination.Width - destinationLeft - destinationRight;
            float destinationCenterHeight = destination.Height - destinationTop - destinationBottom;
            int sourceX0 = source.X;
            int sourceX1 = source.X + sourceLeft;
            int sourceX2 = source.X + source.Width - sourceRight;
            int sourceY0 = source.Y;
            int sourceY1 = source.Y + sourceTop;
            int sourceY2 = source.Y + source.Height - sourceBottom;
            float destinationX0 = destination.X;
            float destinationX1 = destination.X + destinationLeft;
            float destinationX2 = destination.X + destination.Width - destinationRight;
            float destinationY0 = destination.Y;
            float destinationY1 = destination.Y + destinationTop;
            float destinationY2 = destination.Y + destination.Height - destinationBottom;
            return new NineSliceRects
            {
                IsValid = true,
                SourceTopLeft = new Rect(sourceX0, sourceY0, sourceLeft, sourceTop),
                SourceTop = new Rect(sourceX1, sourceY0, sourceCenterWidth, sourceTop),
                SourceTopRight = new Rect(sourceX2, sourceY0, sourceRight, sourceTop),
                SourceLeft = new Rect(sourceX0, sourceY1, sourceLeft, sourceCenterHeight),
                SourceCenter = new Rect(sourceX1, sourceY1, sourceCenterWidth, sourceCenterHeight),
                SourceRight = new Rect(sourceX2, sourceY1, sourceRight, sourceCenterHeight),
                SourceBottomLeft = new Rect(sourceX0, sourceY2, sourceLeft, sourceBottom),
                SourceBottom = new Rect(sourceX1, sourceY2, sourceCenterWidth, sourceBottom),
                SourceBottomRight = new Rect(sourceX2, sourceY2, sourceRight, sourceBottom),
                DestinationTopLeft = new UiRect(destinationX0, destinationY0, destinationLeft, destinationTop),
                DestinationTop = new UiRect(destinationX1, destinationY0, destinationCenterWidth, destinationTop),
                DestinationTopRight = new UiRect(destinationX2, destinationY0, destinationRight, destinationTop),
                DestinationLeft = new UiRect(destinationX0, destinationY1, destinationLeft, destinationCenterHeight),
                DestinationCenter = new UiRect(destinationX1, destinationY1, destinationCenterWidth, destinationCenterHeight),
                DestinationRight = new UiRect(destinationX2, destinationY1, destinationRight, destinationCenterHeight),
                DestinationBottomLeft = new UiRect(destinationX0, destinationY2, destinationLeft, destinationBottom),
                DestinationBottom = new UiRect(destinationX1, destinationY2, destinationCenterWidth, destinationBottom),
                DestinationBottomRight = new UiRect(destinationX2, destinationY2, destinationRight, destinationBottom)
            };
        }

        private static void DrawPatch(DrawingContext g, Image image, UiRect destination, Rect source)
        {
            if (destination.Width <= 0 || destination.Height <= 0 || source.Width <= 0 || source.Height <= 0)
            {
                return;
            }

            DrawImageMatrix(g, image, source, destination, Color.White);
        }

        private static int GetSliceSize(float value, int fallback)
        {
            if (!float.IsFinite(value) || value <= 0f)
            {
                return Math.Max(1, fallback);
            }

            return Math.Max(1, (int)Math.Round(value));
        }

        private static void ClampPair(ref int leading, ref int trailing, int limit)
        {
            leading = Math.Max(0, leading);
            trailing = Math.Max(0, trailing);
            if (limit <= 0)
            {
                leading = 0;
                trailing = 0;
                return;
            }

            int total = leading + trailing;
            if (total <= limit)
            {
                return;
            }

            float scale = limit / (float)total;
            leading = (int)Math.Floor(leading * scale);
            trailing = Math.Max(0, limit - leading);
        }

        private static void ClampPair(ref float leading, ref float trailing, float limit)
        {
            float total = leading + trailing;
            if (total <= limit)
            {
                return;
            }

            float scale = Math.Max(0f, limit) / total;
            leading *= scale;
            trailing = Math.Max(0f, limit - leading);
        }

        private static void DrawWithTint(DrawingContext g, Color tintColor, Action draw)
        {
            bool useTint = tintColor != Color.White;
            if (!useTint)
            {
                draw();
                return;
            }

            Color oldColor = g.GetColor();
            bool oldColorizeImages = g.GetColorizeImages();
            try
            {
                g.SetColorizeImages(true);
                g.SetColor(tintColor);
                draw();
            }
            finally
            {
                g.SetColor(oldColor);
                g.SetColorizeImages(oldColorizeImages);
            }
        }

        private struct NineSliceRects
        {
            public static NineSliceRects Invalid => new()
            {
                IsValid = false
            };

            public bool IsValid;
            public Rect SourceTopLeft;
            public Rect SourceTop;
            public Rect SourceTopRight;
            public Rect SourceLeft;
            public Rect SourceCenter;
            public Rect SourceRight;
            public Rect SourceBottomLeft;
            public Rect SourceBottom;
            public Rect SourceBottomRight;
            public UiRect DestinationTopLeft;
            public UiRect DestinationTop;
            public UiRect DestinationTopRight;
            public UiRect DestinationLeft;
            public UiRect DestinationCenter;
            public UiRect DestinationRight;
            public UiRect DestinationBottomLeft;
            public UiRect DestinationBottom;
            public UiRect DestinationBottomRight;
        }
    }
}
