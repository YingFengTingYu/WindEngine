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
            g.Target.Bind().FillRect(clipped, color, (int)g.DrawMode);
        }

        public void FillRect(Rect rect)
        {
            FillRect(rect.X, rect.Y, rect.Width, rect.Height);
        }

        /// <summary>Draws a rectangle outline with inclusive right and bottom edges.</summary>
        /// <remarks>
        /// The outermost column is <c>x + width</c> and the outermost row is <c>y + height</c>.
        /// To outline an area of <c>w</c> by <c>h</c> pixels from the same origin,
        /// pass <c>w - 1</c> and <c>h - 1</c> as <paramref name="width"/> and <paramref name="height"/>.
        /// </remarks>
        public void DrawRect(int x, int y, int width, int height)
        {
            FillRect(x, y, width + 1, 1);
            FillRect(x, y + height, width + 1, 1);
            FillRect(x, y + 1, 1, height - 1);
            FillRect(x + width, y + 1, 1, height - 1);
        }

        /// <summary>Draws an outline through the inclusive right and bottom edges of <paramref name="rect"/>.</summary>
        /// <remarks>
        /// The right edge is at <c>rect.X + rect.Width</c> and the bottom edge is at <c>rect.Y + rect.Height</c>.
        /// Use <see cref="DrawRectInside(Rect)"/> to outline the same area as <see cref="FillRect(Rect)"/>.
        /// </remarks>
        public void DrawRect(Rect rect)
        {
            DrawRect(rect.X, rect.Y, rect.Width, rect.Height);
        }

        /// <summary>Draws an outline within the pixel bounds used by <see cref="FillRect(Rect)"/>.</summary>
        /// <param name="bounds">The area to outline, with width and height given as pixel counts.</param>
        /// <remarks>Empty bounds are skipped. An area one pixel wide or high is filled once.</remarks>
        public void DrawRectInside(Rect bounds)
        {
            if (bounds.IsEmpty())
                return;

            if (bounds.Width == 1 || bounds.Height == 1)
                FillRect(bounds);
            else
                DrawRect(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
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

            g.Target.Bind().DrawLine(startX, startY, endX, endY, g.EffectiveColorMult, (int)g.DrawMode, false);
        }

        private static void Swap(ref double first, ref double second)
        {
            (first, second) = (second, first);
        }
    }
}
