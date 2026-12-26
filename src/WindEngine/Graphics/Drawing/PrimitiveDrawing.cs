namespace WindEngine.Graphics.Drawing
{
    internal readonly struct PrimitiveDrawing(DrawingContext g)
    {
        public void FillRect(int x, int y, int width, int height)
        {
            if (g.ClippingRectangle.IsEmpty())
            {
                return;
            }

            Color color = g.EffectiveColorMult;
            if (color.Alpha == 0)
            {
                return;
            }

            FRect bounds = new(x + g.TransX, y + g.TransY, width, height);
            FRect clipped = bounds.Intersection(g.ClippingRectangle);
            g.BindGeometry().FillRect(clipped, color, (int)g.DrawMode);
        }

        public void FillRect(Rect rect)
        {
            FillRect(rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void DrawRect(int x, int y, int width, int height)
        {
            if (width <= 0 || height <= 0)
                return;

            if (width <= 2 || height <= 2)
            {
                FillRect(x, y, width, height);
                return;
            }

            FillRect(x, y, width, 1);
            FillRect(x, y + height - 1, width, 1);
            FillRect(x, y + 1, 1, height - 2);
            FillRect(x + width - 1, y + 1, 1, height - 2);
        }

        public void DrawRect(Rect rect)
        {
            DrawRect(rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void ClearRect(int x, int y, int width, int height)
        {
            if (g.ClippingRectangle.IsEmpty())
            {
                return;
            }

            FRect bounds = new(x + g.TransX, y + g.TransY, width, height);
            FRect clipped = bounds.Intersection(g.ClippingRectangle);
            g.Target.Clear(default, clipped);
        }

        public void ClearRect(Rect rect)
        {
            ClearRect(rect.X, rect.Y, rect.Width, rect.Height);
        }

        private bool ClipLine(ref double startX, ref double startY, ref double endX, ref double endY)
        {
            double clippedStartX = startX;
            double clippedStartY = startY;
            double clippedEndX = endX;
            double clippedEndY = endY;
            if (clippedStartX > clippedEndX)
            {
                Swap(ref clippedStartX, ref clippedEndX);
                Swap(ref clippedStartY, ref clippedEndY);
            }

            double clipLeft = g.ClippingRectangle.X;
            double clipRight = g.ClippingRectangle.X + g.ClippingRectangle.Width;
            if (clippedStartX < clipLeft)
            {
                if (clippedEndX < clipLeft)
                {
                    return false;
                }

                clippedStartY += (clipLeft - clippedStartX) * ((clippedEndY - clippedStartY) / (clippedEndX - clippedStartX));
                clippedStartX = clipLeft;
            }

            if (clippedEndX >= clipRight)
            {
                if (clippedStartX >= clipRight)
                {
                    return false;
                }

                clippedEndY += (clipRight - clippedEndX) * ((clippedEndY - clippedStartY) / (clippedEndX - clippedStartX));
                clippedEndX = clipRight;
            }

            if (clippedStartY > clippedEndY)
            {
                Swap(ref clippedStartX, ref clippedEndX);
                Swap(ref clippedStartY, ref clippedEndY);
            }

            double clipTop = g.ClippingRectangle.Y;
            double clipBottom = g.ClippingRectangle.Y + g.ClippingRectangle.Height;
            if (clippedStartY < clipTop)
            {
                if (clippedEndY < clipTop)
                {
                    return false;
                }

                clippedStartX += (clipTop - clippedStartY) * ((clippedEndX - clippedStartX) / (clippedEndY - clippedStartY));
                clippedStartY = clipTop;
            }

            if (clippedEndY >= clipBottom)
            {
                if (clippedStartY >= clipBottom)
                {
                    return false;
                }

                clippedEndX += (clipBottom - clippedEndY) * ((clippedEndX - clippedStartX) / (clippedEndY - clippedStartY));
                clippedEndY = clipBottom;
            }

            startX = clippedStartX;
            startY = clippedStartY;
            endX = clippedEndX;
            endY = clippedEndY;
            return true;
        }

        public void DrawLine(int startXInput, int startYInput, int endXInput, int endYInput)
        {
            if (g.ClippingRectangle.IsEmpty())
            {
                return;
            }

            double startX = startXInput + g.TransX;
            double startY = startYInput + g.TransY;
            double endX = endXInput + g.TransX;
            double endY = endYInput + g.TransY;
            if (!ClipLine(ref startX, ref startY, ref endX, ref endY))
            {
                return;
            }

            g.BindGeometry().DrawLine(startX, startY, endX, endY, g.EffectiveColorMult, (int)g.DrawMode, false);
        }

        private static void Swap(ref double first, ref double second)
        {
            (first, second) = (second, first);
        }
    }
}
