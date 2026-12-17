using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Textures;
using WindEngine.Textures.Decoding;
using WindEngine.Textures.Layout;
using WindEngine.Textures.Pixels;
using static WindEngine.Graphics.Direct3D8.D3D8Native;

namespace WindEngine.Graphics.Direct3D8;

public sealed unsafe partial class D3D8GraphicsDriver
{
    private sealed class SurfaceImage : DeviceImage
    {
        internal nint Handle, Level;
        internal readonly int StorageWidth, StorageHeight;
        internal int Format, Levels;
        private readonly D3D8GraphicsDriver owner;
        private int[] snapshot;

        internal SurfaceImage(D3D8GraphicsDriver owner, int width, int height, TextureAllocation allocation,
            int format, int levels, bool target, nint handle) : base(owner, width, height, target)
        {
            this.owner = owner;
            Handle = handle;
            StorageWidth = allocation.Width;
            StorageHeight = allocation.Height;
            Format = format;
            Levels = levels;
            SetStorageBytes((long)StorageWidth * StorageHeight * (format == Argb ? 4 : 2));
            try
            {
                if (target) Level = Surface(Handle);
                owner.images.Add(this);
            }
            catch
            {
                SetStorageBytes(0);
                ReleaseHandles();
                throw;
            }
        }

        internal void SaveTarget()
        {
            var pixels = new int[checked(PixelWidth * PixelHeight)];
            owner.ReadDeviceImage(this, Region, pixels);
            snapshot = pixels;
        }

        internal void RestoreTarget()
        {
            Check(CreateTexture(owner.device, StorageWidth, StorageHeight, 1, Format, true, out Handle), "Restore target");
            Level = Surface(Handle);
            if (snapshot == null) return;
            owner.WriteDeviceImage(this, Region, snapshot);
            snapshot = null;
        }

        internal void ReleaseHandles()
        {
            Release(ref Level);
            Release(ref Handle);
        }

        protected override void ReleaseResource()
        {
            if (owner.host.IsRenderThread) owner.Remove(this);
            else owner.host.InvokeOnRenderThread(() => owner.Remove(this));
        }
    }

    private SurfaceImage RequireSurface(Image image) => (SurfaceImage)RequireDevice(image);

    private void Remove(SurfaceImage image)
    {
        images.Remove(image);
        try
        {
            if (!disposed)
            {
                if (source == image)
                {
                    FlushDraws();
                    if (!lost) Texture(device, 0);
                    source = null;
                }
                if (target == image) RenderDevice.BindTargets(RenderTargetBinding.Screen);
            }
        }
        finally { image.ReleaseHandles(); }
    }

    public override DeviceImage CreateImage(int width, int height) => AllocateImage(width, height, false);
    public DeviceImage CreateRenderTarget(int width, int height) => AllocateImage(width, height, true);

    private SurfaceImage AllocateImage(int width, int height, bool target)
    {
        ValidateSize(width, height);
        if (!host.IsRenderThread) return host.InvokeOnRenderThread(() => AllocateImage(width, height, target));
        if (target && !supportsTargets) throw new NotSupportedException("Direct3D 8 color targets are unavailable.");
        var allocation = limits.Query(width, height, target ? TextureUsage.RenderTarget : TextureUsage.Sampled).Require(width, height);
        int format = target ? targetFormat : formats.Contains(Argb) ? Argb : Argb4444;
        int hr = CreateTexture(device, allocation.Width, allocation.Height, 1, format, target, out var handle);
        if (hr < 0 && !target && format == Argb && formats.Contains(Argb4444) && hr != DeviceLost)
        {
            format = Argb4444;
            hr = CreateTexture(device, allocation.Width, allocation.Height, 1, format, false, out handle);
        }
        Check(hr, "CreateTexture");
        return new(this, width, height, allocation, format, 1, target, handle);
    }

    public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
    {
        var rgba = PixelConverter.ExpandPackedPixels(pixels, width, height, format);
        var image = CreateImage(width, height);
        try { SetImageData(image, null, rgba); return image; }
        catch { image.Dispose(); throw; }
    }

    public bool ConsumesUploadBeforeReturn => true;
    public bool NeedsAssetPixelSource(string encoding) => false;

    private static int AssetFormat(string encoding) => encoding switch
    {
        "bgra8888" => Argb, "argb4444" => Argb4444, "rgb565" => Rgb565, "argb1555" => Argb1555,
        "bc1" => Dxt1, "bc2" => Dxt3, "bc3" => Dxt5, _ => 0
    };

    public bool SupportsAssetTexture(string encoding, IReadOnlyList<AssetMip> mips)
    {
        if (mips.Count is < 1 or > 13 || !formats.Contains(AssetFormat(encoding))) return false;
        var first = mips[0];
        var allocation = limits.Query(first.Width, first.Height);
        if (!allocation.Available || allocation.Support == FeatureSupport.Emulated) return false;
        bool compressed = encoding is "bc1" or "bc2" or "bc3";
        if (allocation.Support == FeatureSupport.Limited && (mips.Count != 1 || compressed)) return false;
        if (compressed && ((first.Width | first.Height) & 3) != 0) return false;
        if (mips.Count > 1 && ((caps.Texture & 0x4000) == 0 || (caps.Filter & 0x30000) == 0)) return false;
        for (int level = 1; level < mips.Count; level++)
        {
            var prev = mips[level - 1];
            if ((prev.Width == 1 && prev.Height == 1) || mips[level].Width != Math.Max(1, prev.Width / 2) ||
                mips[level].Height != Math.Max(1, prev.Height / 2)) return false;
        }
        return true;
    }

    public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<AssetMip> mips, ReadOnlyMemory<byte> data)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!host.IsRenderThread) return host.InvokeOnRenderThread(() => CreateAssetTexture(encoding, mips, data));
        if (!SupportsAssetTexture(encoding, mips)) throw new NotSupportedException(encoding);
        var top = mips[0];
        int format = AssetFormat(encoding);
        Check(CreateTexture(device, top.Width, top.Height, mips.Count, format, false, out var handle), "Create asset texture");
        var image = new SurfaceImage(this, top.Width, top.Height, limits.Query(top.Width, top.Height), format, mips.Count, false, handle);
        try
        {
            for (int level = 0; level < mips.Count; level++)
            {
                var mip = mips[level];
                int pitch = TextureLayout.Pitch(encoding, mip.Width);
                int rows = format is Dxt1 or Dxt3 or Dxt5 ? (mip.Height + 3) / 4 : mip.Height;
                if (mip.RowPitch != pitch || mip.Length != checked(rows * pitch)) throw new InvalidDataException("Invalid D3D8 mip layout.");
                var bytes = data.Span.Slice(checked((int)mip.Offset), mip.Length);
                var locked = Lock(handle, level, false);
                try
                {
                    if (locked.Pitch < pitch) throw new InvalidDataException("Invalid D3D8 texture pitch.");
                    for (int y = 0; y < rows; y++)
                        bytes.Slice(y * pitch, pitch).CopyTo(new Span<byte>(locked.Bits + y * locked.Pitch, pitch));
                }
                finally { Unlock(handle, level); }
            }
            return image.AccountMipChain(mips);
        }
        catch { image.Dispose(); throw; }
    }

    // Render-target textures cannot be locked. Copy through an image surface, preserving
    // untouched texels on partial uploads. Ordinary managed textures can be locked directly.
    protected override void ReadDeviceImage(DeviceImage image, Rect region, int[] data)
    {
        if (!host.IsRenderThread) { host.InvokeOnRenderThread(() => ReadDeviceImage(image, region, data)); return; }
        Transfer((SurfaceImage)image, region, data, null);
    }

    protected override void WriteDeviceImage(DeviceImage image, Rect region, Array data)
    {
        if (!host.IsRenderThread) { host.InvokeOnRenderThread(() => WriteDeviceImage(image, region, data)); return; }
        Transfer((SurfaceImage)image, region, null, ToRgba(data, region));
    }

    private void Transfer(SurfaceImage image, Rect region, int[] destination, byte[] upload)
    {
        bool read = upload == null;
        bool staging = image.IsRenderTarget;
        if (staging && image.Level == 0)
            throw new InvalidOperationException("The Direct3D 8 target is unavailable during device reset.");
        if (staging) EndScene();
        else if (source == image) FlushDraws();
        if (source == image && !lost) Texture(device, 0);
        if (!read && (image.Levels > 1 || image.Format is not (Argb or Argb4444)))
        {
            Promote(image, region, upload);
            return;
        }
        nint resource = staging ? Staging(device, image.StorageWidth, image.StorageHeight, image.Format) : image.Handle;
        int level = staging ? -1 : 0;
        try
        {
            if (staging && (read || region.Width != image.PixelWidth || region.Height != image.PixelHeight))
                Copy(device, image.Level, resource);
            var locked = Lock(resource, level, read);
            try
            {
                if (read) ReadPixels(image, locked, region, destination);
                else WritePixels(image, locked, region, upload);
            }
            finally { Unlock(resource, level); }
            if (staging && !read) Copy(device, resource, image.Level);
        }
        finally { if (staging) Release(ref resource); }
    }

    // Editing an asset invalidates its mip chain. Keep the image identity and replace
    // the underlying resource only after the new base level has uploaded successfully.
    private void Promote(SurfaceImage image, Rect region, byte[] upload)
    {
        using var replacement = AllocateImage(image.PixelWidth, image.PixelHeight, false);
        if (region.Width != image.PixelWidth || region.Height != image.PixelHeight)
        {
            var pixels = new int[checked(image.PixelWidth * image.PixelHeight)];
            ReadDeviceImage(image, image.Region, pixels);
            WriteDeviceImage(replacement, replacement.Region, pixels);
        }
        Transfer(replacement, region, null, upload);
        Release(ref image.Handle);
        image.Handle = replacement.Handle;
        replacement.Handle = 0;
        image.Format = replacement.Format;
        image.Levels = 1;
        image.SetStorageBytes(replacement.StorageBytes);
    }

    private static void ReadPixels(SurfaceImage image, LockedRect locked, Rect region, int[] data)
    {
        if (image.Format is not (Argb or Argb4444))
        {
            string encoding = image.Format switch
            {
                Dxt1 => "bc1", Dxt3 => "bc2", Dxt5 => "bc3", Rgb565 => "rgb565", Argb1555 => "argb1555",
                _ => throw new NotSupportedException("Unknown D3D8 texture format.")
            };
            int width = image.PixelWidth, height = image.PixelHeight;
            int rows = image.Format is Dxt1 or Dxt3 or Dxt5 ? (height + 3) / 4 : height;
            var source = new ReadOnlySpan<byte>(locked.Bits, checked(locked.Pitch * rows));
            var rgba = new byte[checked(width * height * 4)];
            TextureDecoder.DecodePitched(encoding, source, width, height, locked.Pitch, rgba);
            CopyReadback(region, data, width, rgba);
            return;
        }
        int i = 0;
        for (int y = 0; y < region.Height; y++)
        {
            byte* line = locked.Bits + (region.Y + y) * locked.Pitch;
            for (int x = region.X; x < region.X + region.Width && i < data.Length; x++)
            {
                if (image.Format == Argb)
                {
                    uint p = ((uint*)line)[x];
                    data[i++] = (int)((p & 0xff00ff00) | (p >> 16 & 255) | (p & 255) << 16);
                }
                else
                {
                    int p = ((ushort*)line)[x];
                    data[i++] = ((p >> 8 & 15) | (p >> 4 & 15) << 8 | (p & 15) << 16 | p >> 12 << 24) * 17;
                }
            }
        }
    }

    private static void WritePixels(SurfaceImage image, LockedRect locked, Rect region, byte[] rgba)
    {
        int width = region.Width, height = region.Height;
        bool right = region.X + width == image.PixelWidth && image.StorageWidth > image.PixelWidth;
        bool bottom = region.Y + height == image.PixelHeight && image.StorageHeight > image.PixelHeight;
        if (right || bottom) rgba = TexturePadding.ExtendBorder(rgba, ref width, ref height, right, bottom);
        int i = 0;
        for (int y = 0; y < height; y++)
        {
            byte* line = locked.Bits + (region.Y + y) * locked.Pitch;
            for (int x = region.X; x < region.X + width; x++, i += 4)
            {
                if (image.Format == Argb)
                    ((uint*)line)[x] = (uint)(rgba[i + 2] | rgba[i + 1] << 8 | rgba[i] << 16 | rgba[i + 3] << 24);
                else
                    ((ushort*)line)[x] = (ushort)(rgba[i + 2] >> 4 | rgba[i + 1] & 0xf0 |
                        (rgba[i] & 0xf0) << 4 | (rgba[i + 3] & 0xf0) << 8);
            }
        }
    }
}
