using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;
using WindEngine.Graphics.Imaging;
using WindEngine.Textures;
using WindEngine.Textures.Layout;
using WindEngine.Textures.Pixels;

namespace WindEngine.Graphics.Xna
{
    public sealed partial class XnaGraphicsDriver : IAssetTextureDriver
    {
        private const int ReachLimit = 2048;
        public int MaxAssetTextureWidth => ReachLimit;
        public int MaxAssetTextureHeight => ReachLimit;
        public bool ConsumesUploadBeforeReturn => true;
        public bool NeedsAssetPixelSource(string encoding) => encoding != "rgba8888";

        private void ValidateReachSize(int width, int height)
        {
            ValidateSize(width, height);
            if (width > ReachLimit || height > ReachLimit)
                throw new NotSupportedException("WP7 Reach textures cannot exceed 2048 pixels per side.");
        }

        private static SurfaceFormat? FormatFor(string encoding) => encoding switch
        {
            "rgba8888" => SurfaceFormat.Color,
            // WindEngine names packed words high bit first. XNA names channels in memory order.
            "rgb565" => SurfaceFormat.Bgr565,
            "argb4444" => SurfaceFormat.Bgra4444,
            "argb1555" => SurfaceFormat.Bgra5551,
            "bc1" => SurfaceFormat.Dxt1,
            "bc2" => SurfaceFormat.Dxt3,
            "bc3" => SurfaceFormat.Dxt5,
            _ => null
        };

        private static void ReadPacked(Texture2D texture, Rect region, int[] pixels)
        {
            string encoding = texture.Format switch
            {
                SurfaceFormat.Bgr565 => "rgb565",
                SurfaceFormat.Bgra4444 => "argb4444",
                SurfaceFormat.Bgra5551 => "argb1555",
                _ => throw new NotSupportedException("This texture cannot be read as RGBA.")
            };
            int size = region.Width * region.Height;
            var bytes = new byte[size * 2];
            texture.GetData(0, Area(region), bytes, 0, bytes.Length);
            var rgba = new byte[size * 4];
            PixelConverter.DecodePackedPixels(encoding, new ReadOnlySpan<byte>(bytes), new Span<byte>(rgba));
            System.Buffer.BlockCopy(rgba, 0, pixels, 0, rgba.Length);
        }

        // Mutable images can receive arbitrary RGBA edits, including alpha on a 565 texture.
        private Texture2D Promote(Surface surface, Rect region)
        {
            var old = surface.Texture;
            int width = old.Width, height = old.Height;
            var next = new Texture2D(graphics, width, height, false, SurfaceFormat.Color);
            try
            {
                if (region.Width != width || region.Height != height)
                {
                    var pixels = new int[width * height];
                    ReadDeviceImage(surface, new Rect(0, 0, width, height), pixels);
                    next.SetData(pixels);
                }
            }
            catch { next.Dispose(); throw; }
            surface.Texture = next;
            old.Dispose();
            return next;
        }

        private static bool PowerOfTwo(int n) => (n & (n - 1)) == 0;

        public bool SupportsAssetTexture(string encoding, IList<AssetMip> mips)
        {
            if (mips == null || mips.Count == 0 || !FormatFor(encoding).HasValue) return false;
            var top = mips[0];
            if (top == null || top.Width < 1 || top.Height < 1 || top.Width > ReachLimit || top.Height > ReachLimit)
                return false;
            bool compressed = encoding is "bc1" or "bc2" or "bc3";
            if (compressed && ((top.Width | top.Height) & 3) != 0) return false;
            if ((compressed || mips.Count > 1) && (!PowerOfTwo(top.Width) || !PowerOfTwo(top.Height))) return false;
            int w = top.Width, h = top.Height;
            for (int level = 0; level < mips.Count; level++)
            {
                var mip = mips[level];
                if (mip == null || mip.Width != w || mip.Height != h || mip.Offset < 0 ||
                    mip.RowPitch != TextureLayout.Pitch(encoding, w) ||
                    mip.Length != TextureLayout.ByteCount(encoding, w, h)) return false;
                if (w == 1 && h == 1) return level == mips.Count - 1;
                w = Math.Max(1, w / 2);
                h = Math.Max(1, h / 2);
            }
            // XNA allocates a complete pyramid or just the base level.
            return mips.Count == 1;
        }

        public DeviceImage CreateAssetTexture(string encoding, IList<AssetMip> mips, ReadOnlyMemory<byte> data)
        {
            if (disposed) throw new ObjectDisposedException(nameof(XnaGraphicsDriver));
            if (!SupportsAssetTexture(encoding, mips)) throw new NotSupportedException("Invalid Reach texture layout: " + encoding);
            var top = mips[0];
            var texture = new Texture2D(graphics, top.Width, top.Height, mips.Count > 1, FormatFor(encoding).Value);
            try
            {
                for (int i = 0; i < mips.Count; i++) UploadLevel(texture, i, mips[i], data);
                return new Surface(this, texture).AccountMipChain(mips);
            }
            catch { texture.Dispose(); throw; }
        }

        private static void UploadLevel(Texture2D texture, int level, AssetMip mip, ReadOnlyMemory<byte> data)
        {
            var bytes = data.Slice(checked((int)mip.Offset), mip.Length);
            if (MemoryMarshal.TryGetArray(bytes, out var slice))
                texture.SetData(level, null, slice.Array, slice.Offset, slice.Count);
            else
                texture.SetData(level, null, bytes.ToArray(), 0, bytes.Length);
        }
    }
}
