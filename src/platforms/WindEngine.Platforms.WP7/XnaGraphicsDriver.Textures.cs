using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;
using WindEngine.Graphics.Imaging;
using WindEngine.Textures;
using WindEngine.Textures.Layout;

namespace WindEngine.Platforms.WP7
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
            _ => null
        };

        public bool SupportsAssetTexture(string encoding, IList<AssetMip> mips)
        {
            if (mips == null || mips.Count != 1 || !FormatFor(encoding).HasValue) return false;
            var top = mips[0];
            if (top == null || top.Width < 1 || top.Height < 1 || top.Width > ReachLimit || top.Height > ReachLimit)
                return false;
            return top.RowPitch == TextureLayout.Pitch(encoding, top.Width) &&
                top.Length == TextureLayout.ByteCount(encoding, top.Width, top.Height) && top.Offset >= 0;
        }

        public DeviceImage CreateAssetTexture(string encoding, IList<AssetMip> mips, ReadOnlyMemory<byte> data)
        {
            if (disposed) throw new ObjectDisposedException(nameof(XnaGraphicsDriver));
            if (!SupportsAssetTexture(encoding, mips)) throw new NotSupportedException("Invalid Reach texture layout: " + encoding);
            var top = mips[0];
            var texture = new Texture2D(graphics, top.Width, top.Height, false, FormatFor(encoding).Value);
            try
            {
                UploadLevel(texture, 0, top, data);
                return new Surface(this, texture);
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
