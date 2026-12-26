using WindEngine.Graphics.Imaging;
namespace WindEngine.Graphics.Drawing
{
    internal readonly struct ImageDrawing(DrawingContext g)
    {
        /// <summary>Draw using an explicit matrix; coordinates do not inherit DrawingContext translation.</summary>
        public void BltMatrix(Image image, ref Transform2D transform, FRect clip, Color color, DrawMode drawMode, Rect source)
        {
            if (clip.IsEmpty())
            {
                return;
            }

            g.BindGeometry().BltMatrix(image, 0, 0, ref transform, clip, color, (int)drawMode, source, g.LinearBlend);
        }

        public void DrawImageTransformHelper(Image image, ref Transform2D transform, Rect srcRect, float x, float y, bool blend)
        {
            if (g.ClippingRectangle.IsEmpty())
            {
                return;
            }

            g.BindGeometry().BltMatrix(image, x + g.TransX, y + g.TransY, ref transform, g.ClippingRectangle, g.State.ImageColor, (int)g.DrawMode, srcRect, blend);
        }

        public void DrawImage(Image image, int x, int y) =>
            DrawImage(image, x, y, new Rect(0, 0, image.GetWidth(), image.GetHeight()));

        public void DrawImage(Image image, int xInput, int yInput, Rect srcRect) =>
            DrawRegion(image, xInput, yInput, srcRect, g.ClippingRectangle);

        private void DrawRegion(Image image, int left, int top, Rect source, FRect clip)
        {
            if (clip.IsEmpty() || !Fits(image, source)) return;
            double x = left + g.TransX;
            double y = top + g.TransY;
            FRect destination = new(g.ScaleOrigX + (x - g.ScaleOrigX) * g.ScaleX,
                g.ScaleOrigY + (y - g.ScaleOrigY) * g.ScaleY, source.Width * g.ScaleX, source.Height * g.ScaleY);
            Stretch(image, destination, source, clip, false);
        }

        private static bool Fits(Image image, Rect source) => !source.IsEmpty() &&
            source.X + source.Width <= image.GetWidth() && source.Y + source.Height <= image.GetHeight();

        private void Stretch(Image image, FRect destination, Rect source, FRect clip, bool mirror)
        {
            g.BindGeometry().BltStretched(image, destination, source, clip, g.State.ImageColor,
                (int)g.DrawMode, g.FastStretch, mirror);
        }

        public void DrawImage(Image image, Rect destRect, Rect srcRect) => DrawImageMirror(image, destRect, srcRect, false);

        public void DrawImage(Image image, int x, int y, int stretchedWidth, int stretchedHeight) =>
            DrawImage(image, new Rect(x, y, stretchedWidth, stretchedHeight), new Rect(0, 0, image.Width, image.Height));

        public void DrawImageF(Image image, float x, float y) => DrawImageF(image, x, y, new Rect(0, 0, image.Width, image.Height));

        public void DrawImageF(Image image, float x, float y, Rect srcRect)
        {
            if (g.ClippingRectangle.IsEmpty()) return;
            g.BindGeometry().BltF(image, x + g.TransX, y + g.TransY, srcRect, g.ClippingRectangle,
                g.State.ImageColor, (int)g.DrawMode);
        }

        public void DrawImageMirror(Image image, int x, int y, bool mirror) =>
            DrawImageMirror(image, x, y, new Rect(0, 0, image.Width, image.Height), mirror);

        public void DrawImageMirror(Image image, int x, int y, Rect srcRect, bool mirror)
        {
            if (!mirror)
            {
                DrawImage(image, x, y, srcRect);
                return;
            }
            if (g.ClippingRectangle.IsEmpty() || !Fits(image, srcRect)) return;
            DrawImageMirror(image, new Rect(x, y, srcRect.Width, srcRect.Height), srcRect, true);
        }

        public void DrawImageMirror(Image image, Rect destRect, Rect srcRect, bool mirror)
        {
            if (g.ClippingRectangle.IsEmpty()) return;
            FRect destination = new(destRect.X + g.TransX, destRect.Y + g.TransY, destRect.Width, destRect.Height);
            Stretch(image, destination, srcRect, g.ClippingRectangle, mirror);
        }

        public void DrawImageRotatedF(Image image, float x, float y, double rot)
        {
            DrawImageRotatedF(image, x, y, rot, new Rect(0, 0, image.GetWidth(), image.GetHeight()));
        }

        public void DrawImageRotatedF(Image image, float x, float y, double rot, Rect srcRect)
        {
            int centerX = srcRect.Width / 2;
            int centerY = srcRect.Height / 2;
            DrawImageRotatedF(image, x, y, rot, centerX, centerY, srcRect);
        }

        public void DrawImageRotatedF(Image image, float x, float y, double rot, float rotCenterX, float rotCenterY)
        {
            DrawImageRotatedF(image, x, y, rot, rotCenterX, rotCenterY, new Rect(0, 0, image.GetWidth(), image.GetHeight()));
        }

        public void DrawImageRotatedF(Image image, float x, float y, double rot, float rotCenterX, float rotCenterY, Rect srcRect)
        {
            if (g.ClippingRectangle.IsEmpty())
            {
                return;
            }

            x += g.TransX;
            y += g.TransY;
            Rect source = srcRect;
            g.BindGeometry().BltRotated(image, x, y, source, g.ClippingRectangle, g.State.ImageColor, (int)g.DrawMode, rot, rotCenterX, rotCenterY);
        }

        public void DrawImageMatrix(Image image, ref Transform2D matrix, Rect srcRect, float x, float y) =>
            DrawImageTransformHelper(image, ref matrix, srcRect, x, y, g.LinearBlend);

        public void DrawImageTransform(Image image, ref Transform2D transform, float x, float y)
        {
            Rect srcRect = new(0, 0, image.Width, image.Height);
            DrawImageTransformHelper(image, ref transform, srcRect, x, y, false);
        }

        public void DrawImageCel(Image imageStrip, int x, int y, int cel)
        {
            DrawImageCel(imageStrip, x, y, cel % imageStrip.NumCols, cel / imageStrip.NumCols);
        }

        public void DrawImageCel(Image imageStrip, Rect destRect, int cel)
        {
            DrawImageCel(imageStrip, destRect, cel % imageStrip.NumCols, cel / imageStrip.NumCols);
        }

        public void DrawImageCel(Image imageStrip, int x, int y, int celCol, int celRow)
        {
            if (TryGetCell(imageStrip, celCol, celRow, out Rect source))
                DrawImage(imageStrip, x, y, source);
        }

        public void DrawImageCel(Image imageStrip, Rect destRect, int celCol, int celRow)
        {
            if (!TryGetCell(imageStrip, celCol, celRow, out Rect source)) return;
            if (source.Width == destRect.Width && source.Height == destRect.Height)
                DrawImage(imageStrip, destRect.X, destRect.Y, source);
            else
                DrawImage(imageStrip, destRect, source);
        }

        private static bool TryGetCell(Image image, int column, int row, out Rect source)
        {
            source = default;
            if (row < 0 || column < 0 || row >= image.NumRows || column >= image.NumCols) return false;
            int width = image.Width / image.NumCols;
            int height = image.Height / image.NumRows;
            source = new Rect(width * column, height * row, width, height);
            return true;
        }

        public void DrawImageBox(Rect dest, Image componentImage)
        {
            DrawImageBox(new Rect(0, 0, componentImage.Width, componentImage.Height), dest, componentImage);
        }

        public void DrawImageBox(Rect src, Rect dest, Image componentImage)
        {
            if (src.IsEmpty() || g.ClippingRectangle.IsEmpty()) return;
            int left = src.X, top = src.Y;
            int w = src.Width / 3, h = src.Height / 3;
            int tileWidth = src.Width - 2 * w, tileHeight = src.Height - 2 * h;
            int right = left + w + tileWidth, bottom = top + h + tileHeight;
            int endX = dest.X + dest.Width - w, endY = dest.Y + dest.Height - h;
            DrawImage(componentImage, dest.X, dest.Y, new Rect(left, top, w, h));
            DrawImage(componentImage, endX, dest.Y, new Rect(right, top, w, h));
            DrawImage(componentImage, dest.X, endY, new Rect(left, bottom, w, h));
            DrawImage(componentImage, endX, endY, new Rect(right, bottom, w, h));

            // Clip partial tiles locally so the caller's clip and render target never change.
            int middleWidth = dest.Width - 2 * w, middleHeight = dest.Height - 2 * h;
            int columns = (middleWidth + tileWidth - 1) / tileWidth;
            int rows = (middleHeight + tileHeight - 1) / tileHeight;
            FRect horizontal = g.IntersectClip(dest.X + w, dest.Y, middleWidth, dest.Height);
            FRect vertical = g.IntersectClip(dest.X, dest.Y + h, dest.Width, middleHeight);
            FRect middle = g.IntersectClip(dest.X + w, dest.Y + h, middleWidth, middleHeight);
            for (int column = 0; column < columns; column++)
            {
                int x = dest.X + w + column * tileWidth;
                DrawRegion(componentImage, x, dest.Y, new(left + w, top, tileWidth, h), horizontal);
                DrawRegion(componentImage, x, endY, new(left + w, bottom, tileWidth, h), horizontal);
            }
            for (int row = 0; row < rows; row++)
            {
                int y = dest.Y + h + row * tileHeight;
                DrawRegion(componentImage, dest.X, y, new(left, top + h, w, tileHeight), vertical);
                DrawRegion(componentImage, endX, y, new(right, top + h, w, tileHeight), vertical);
            }
            if (middle.IsEmpty()) return;
            for (int column = 0; column < columns; column++)
            for (int row = 0; row < rows; row++)
            {
                DrawRegion(componentImage, dest.X + w + column * tileWidth, dest.Y + h + row * tileHeight,
                    new(left + w, top + h, tileWidth, tileHeight), middle);
            }
        }
    }
}
