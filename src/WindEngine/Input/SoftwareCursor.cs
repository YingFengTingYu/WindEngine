using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
namespace WindEngine
{
    /// <summary>A cursor overlay for platforms without an operating-system pointer surface.</summary>
    public sealed class SoftwareCursor : IDisposable
    {
        private readonly RenderContext render;
        private readonly DrawingContext graphics;
        private CursorRequest request = new(MouseCursorType.Normal, default, 0, 0, 0, 0);
        private DeviceImage image;
        public SoftwareCursor(RenderContext render)
        {
            this.render = render;
            this.graphics = render.CreateGraphics();
        }

        public void Set(CursorRequest request)
        {
            DeviceImage next = null;
            if (!request.Png.IsEmpty)
            {
                StbImageSharp.ImageResult decoded = StbImageSharp.ImageResult.FromMemory(request.Png.ToArray(), StbImageSharp.ColorComponents.RedGreenBlueAlpha);
                if (decoded.Width != request.Width || decoded.Height != request.Height)
                {
                    throw new InvalidDataException("Cursor dimensions do not match the image.");
                }

                int[] pixels = new int[decoded.Width * decoded.Height];
                for (int index = 0; index < pixels.Length; index++)
                {
                    int offset = index * 4, alpha = decoded.Data[offset + 3];
                    pixels[index] = (alpha << 24) | ((decoded.Data[offset + 2] * alpha / 255) << 16) | ((decoded.Data[offset + 1] * alpha / 255) << 8) | (decoded.Data[offset] * alpha / 255);
                }

                next = this.render.GraphicsDriver.CreateImage(decoded.Width, decoded.Height);
                try
                {
                    this.render.GraphicsDriver.SetImageData(next, pixels);
                }
                catch
                {
                    next.Dispose();
                    throw;
                }
            }

            this.image?.Dispose();
            this.image = next;
            this.request = request;
        }

        public void Draw(InputPoint position)
        {
            int x = (int)this.render.ScreenScales.InvMapTouchX(position.X);
            int y = (int)this.render.ScreenScales.InvMapTouchY(position.Y);
            this.graphics.Reset();
            this.render.GraphicsDriver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            try
            {
                if (this.image != null)
                {
                    this.graphics.DrawImage(this.image, x - this.request.HotSpotX, y - this.request.HotSpotY);
                }
                else
                {
                    this.graphics.SetColor(new Color(0, 0, 0));
                    this.graphics.FillRect(x - 1, y - 1, 4, 17);
                    this.graphics.FillRect(x - 1, y - 1, 11, 4);
                    this.graphics.SetColor(new Color(255, 255, 255));
                    this.graphics.FillRect(x, y, 2, 14);
                    this.graphics.FillRect(x, y, 8, 2);
                }
            }
            finally
            {
                this.render.GraphicsDriver.EndFrame();
            }
        }

        public void Dispose()
        {
            this.image?.Dispose();
            this.image = null;
            this.graphics.PrepareForReuse();
        }
    }
}
