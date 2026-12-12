using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Buffers;
using static StbTrueTypeSharp.StbTrueType;

namespace WindEngine.Fonts.Atlas
{
    internal sealed unsafe class GlyphAtlas
    {
        private stbrp_context packer;
        public Image Image { get; }
        public object LifetimeOwner { get; }
        internal AtlasUse Use { get; } = new();

        internal long Bytes => (long)Image.TextureWidth * Image.TextureHeight * 4;
        public GlyphAtlas(RenderContext renderContext, object lifetimeOwner, int width, int height)
        {
            LifetimeOwner = lifetimeOwner;
            fixed (stbrp_context* context = &this.packer)
            {
                stbrp_init_target(context, width, height, null, 0);
            }

            Image = renderContext.GraphicsDriver.CreateImage(width, height);
            byte[] clear = ArrayPool<byte>.Shared.Rent(width * height * 4);
            try
            {
                clear.AsSpan(0, width * height * 4).Clear();
                renderContext.GraphicsDriver.SetImageData(Image, new Rect(0, 0, width, height), clear);
            }
            catch
            {
                Image.Dispose();
                throw;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(clear);
            }
        }

        public Rect? TryPack(int width, int height)
        {
            // The bundled shelf packer only checks the vertical limit after moving
            // to a fresh row. Oversized strikes must go to a larger page.
            if (width > Image.TextureWidth || height > Image.TextureHeight) return null;
            stbrp_rect rectangle = new()
            {
                w = width,
                h = height
            };
            fixed (stbrp_context* context = &this.packer)
            {
                stbrp_pack_rects(context, &rectangle, 1);
            }

            return rectangle.was_packed != 0 ? new Rect(rectangle.x, rectangle.y, width, height) : null;
        }
    }

    internal sealed class AtlasUse { internal long Stamp; }
    internal readonly record struct AtlasGlyph(Image Image, Rect Source, int X, int Y, AtlasUse AtlasUse);
}
