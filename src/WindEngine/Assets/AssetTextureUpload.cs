using System.Buffers.Binary;
using System.Runtime.InteropServices;
using TextureCompressor.Registry;

namespace WindEngine.Assets;

// Storage describes the bytes read from the bundle or .tex. Upload describes the bytes passed to the driver.
internal readonly record struct TexturePlan(string CacheEncoding, string StorageEncoding, AssetMip[] StorageLevels,
    int StorageLength, string UploadEncoding, AssetMip[] UploadLevels, int UploadLength, int[] PhysicalOrder, bool Native)
{
    internal int Capacity => Math.Max(StorageLength, UploadLength);
}
internal readonly record struct PreparedTexture(string Encoding, AssetMip[] Levels, ReadOnlyMemory<byte> Data, bool Native);

internal static class AssetTextureUpload
{
    internal static TexturePlan Plan(IGraphicsDriver driver, AssetTextureInfo texture, int length)
        => PlanForDevice(driver as IAssetTextureDriver, texture, length);

    // Capability queries stay on the graphics owner. The resulting plan can run on a worker.
    internal static TexturePlan PlanForDevice(IAssetTextureDriver driver, AssetTextureInfo texture, int length)
    {
        var mips = texture.Mips;
        if (mips == null || mips.Length is < 1 or > 13) throw new InvalidDataException("Missing or excessive mip levels.");
        string source = texture.Encoding;
        bool basis = source is "uastc" or "etc1s";
        var coder = basis || source == "rgba8888" ? null : TextureCoderManager.Global.GetCoder(AssetTextureCodec.Format(source));
        for (int i = 0; i < mips.Length; i++)
        {
            var m = mips[i];
            if (m.Width is < 1 or > 4096 || m.Height is < 1 or > 4096 || m.Offset < 0 || m.Length <= 0 || m.Offset > length - m.Length ||
                i > 0 && (m.Width != Math.Max(1, mips[i-1].Width/2) || m.Height != Math.Max(1, mips[i-1].Height/2)))
                throw new InvalidDataException("Invalid texture mip descriptor.");
            if (i > 0 && mips[i-1].Width == 1 && mips[i-1].Height == 1)
                throw new InvalidDataException("Mip chain continues past its terminal level.");
            if (!basis && (m.RowPitch != AssetTextureCodec.Pitch(source, m.Width) ||
                m.Length != (coder?.GetEncodedByteCount(m.Width, m.Height) ?? checked(m.Width*m.Height*4))))
                throw new InvalidDataException("Invalid texture storage layout.");
            for (int j = 0; j < i; j++)
                if (m.Offset < mips[j].Offset + mips[j].Length && mips[j].Offset < m.Offset + m.Length)
                    throw new InvalidDataException("Overlapping texture mip levels.");
        }

        if (driver != null && (mips[0].Width > driver.MaxAssetTextureWidth || mips[0].Height > driver.MaxAssetTextureHeight))
            throw new NotSupportedException($"Texture {mips[0].Width}x{mips[0].Height} exceeds the device limit {driver.MaxAssetTextureWidth}x{driver.MaxAssetTextureHeight}. Build assets with a matching maxTextureSize.");
        string upload = SelectLayout(driver, texture);
        if (upload == null && mips.Length > 1)
        {
            mips = [mips[0]];
            upload = SelectLayout(driver, texture with { Mips = mips });
        }
        bool native = upload != null;
        upload ??= "rgba8888"; // The generic image API accepts a single RGBA8 level.
        bool raw = IsSourcePixelLayout(source);
        string cached = null;
        if (!raw && source != upload) cached = basis && !IsPixelLayout(upload) ? upload : "rgba4444";
        string storage = cached ?? source;
        var storedLevels = cached == null ? mips : PackedLevels(storage, mips, out length);

        var uploadedLevels = storedLevels;
        int uploadLength = length;
        bool expand = storage is "rgba4444" or "rgb565" or "rgba5551" && upload is "rgba8888" or "bgra8888";
        int[] order = null;
        if (expand)
        {
            for (int i = 1; i < storedLevels.Length; i++)
                if (storedLevels[i].Offset < storedLevels[i - 1].Offset)
                {
                    order = PhysicalOrder(storedLevels);
                    break;
                }
            uploadedLevels = PackedLevels(upload, storedLevels, out uploadLength, order);
        }
        return new(cached, storage, storedLevels, length, upload, uploadedLevels, uploadLength, order, native);
    }

    private static bool IsSourcePixelLayout(string encoding) => encoding is "rgba8888" or "rgba4444" or "rgba5551" or "rgb565";
    internal static bool IsPixelLayout(string encoding) => IsSourcePixelLayout(encoding) ||
        encoding is "bgra8888" or "argb4444" or "bgra4444" or "argb1555" or "bgr565";

    private static string SelectLayout(IAssetTextureDriver driver, AssetTextureInfo info)
    {
        if (driver == null) return null;
        string source = info.Encoding;
        var mips = info.Mips;
        if (source is "etc1s" or "uastc")
        {
            if (BasisTranscoder.Select(driver, info) is {} target) return target;
        }
        else if (driver.SupportsAssetTexture(source, mips)) return source;

        if (source == "rgb565" && SupportsLayout(driver, info, "bgr565")) return "bgr565";
        if (source == "rgba5551" && SupportsLayout(driver, info, "argb1555")) return "argb1555";
        if (source is not ("rgba8888" or "rgb565" or "rgba5551"))
        {
            if (source != "rgba4444" && SupportsLayout(driver, info, "rgba4444")) return "rgba4444";
            if (SupportsLayout(driver, info, "argb4444")) return "argb4444";
            if (SupportsLayout(driver, info, "bgra4444")) return "bgra4444";
        }
        if (source != "rgba8888" && SupportsLayout(driver, info, "rgba8888")) return "rgba8888";
        if (SupportsLayout(driver, info, "bgra8888")) return "bgra8888";
        return null;
    }

    internal static bool SupportsLayout(IAssetTextureDriver driver, AssetTextureInfo info, string target)
    {
        var source = info.Mips;
        bool raw = IsSourcePixelLayout(info.Encoding);
        if (raw && AssetTextureCodec.Pitch(info.Encoding, 1) == AssetTextureCodec.Pitch(target, 1))
            return driver.SupportsAssetTexture(target, source);
        int[] order = null;
        if (raw)
            for (int i = 1; i < source.Length; i++)
                if (source[i].Offset < source[i-1].Offset) { order = PhysicalOrder(source); break; }
        return driver.SupportsAssetTexture(target, PackedLevels(target, source, out _, order));
    }

    private static int[] PhysicalOrder(AssetMip[] mips)
    {
        var order = new int[mips.Length];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) => mips[a].Offset.CompareTo(mips[b].Offset));
        return order;
    }

    private static AssetMip[] PackedLevels(string encoding, AssetMip[] mips, out int size, int[] order = null)
    {
        var coder = IsPixelLayout(encoding) ? null : TextureCoderManager.Global.GetCoder(AssetTextureCodec.Format(encoding));
        var levels = new AssetMip[mips.Length];
        size = 0;
        for (int index = 0; index < levels.Length; index++)
        {
            int i = order?[index] ?? index;
            var m = mips[i];
            int pitch = AssetTextureCodec.Pitch(encoding, m.Width);
            int length = coder?.GetEncodedByteCount(m.Width, m.Height) ?? checked(pitch * m.Height);
            levels[i] = new(m.Width, m.Height, size, length, pitch);
            size = checked(size + length);
        }
        return levels;
    }

    internal static ResourcePayload Read(TexturePlan plan, TextureConversionCache cache, AssetDecodeBuffers buffers,
        Stream stream, AssetBlob blob, AssetTextureInfo info, bool borrow, AssetPackage package = null)
    {
        // The borrowing contract covers CreateAssetTexture only. Generic image drivers may retain the array.
        borrow &= plan.Native;
        if (plan.CacheEncoding != null)
            return ReadConverted(plan, cache, buffers, stream, blob, info, blob.Hash, borrow, null, package);
        using var opened = stream == null ? package.OpenBlob(blob) : null;
        var payload = buffers.Read(stream ?? opened, blob, info, borrow, plan.Capacity);
        try { payload.Prepared = PrepareLayout(plan, payload); return payload; }
        catch { payload.Dispose(); throw; }
    }

    internal static PreparedTexture Prepare(TexturePlan plan, ResourcePayload source, TextureConversionCache cache)
    {
        if (plan.CacheEncoding == null) return PrepareLayout(plan, source);
        using var payload = ReadConverted(plan, cache, null, null, null, source.Texture, source.BlobHash, false, source);
        return payload.Prepared.Value;
    }

    private static ResourcePayload ReadConverted(TexturePlan plan, TextureConversionCache cache, AssetDecodeBuffers buffers,
        Stream stream, AssetBlob blob, AssetTextureInfo info, string hash, bool borrow, ResourcePayload source, AssetPackage package = null)
    {
        string key = cache.GetKey(hash, blob?.BundleHash, info, plan.CacheEncoding, plan.StorageLevels.Length);
        var output = buffers?.Allocate(info, hash, plan.StorageLength, plan.Capacity, borrow)
            ?? new ResourcePayload(GC.AllocateUninitializedArray<byte>(plan.Capacity), null, plan.StorageLength) { Texture = info };
        try
        {
            if (!cache.TryRead(key, output.WritableBytes))
            {
                using var opened = source == null && stream == null ? package.OpenBlob(blob) : null;
                using var input = source == null ? buffers.Read(stream ?? opened, blob, info, true) : null;
                ConvertSource(plan, source ?? input, output.WritableBytes);
                cache.Put(key, output.Bytes.Span);
            }
            output.Prepared = PrepareLayout(plan, output);
            return output;
        }
        catch { output.Dispose(); throw; }
    }

    private static void ConvertSource(TexturePlan plan, ResourcePayload source, Span<byte> output)
    {
        var info = source.Texture;
        if (info.Encoding is "uastc" or "etc1s")
        {
            var layout = BasisContainer.Describe(source.Bytes.Span);
            if (layout.Encoding != info.Encoding || !layout.Mips.AsSpan().SequenceEqual(info.Mips))
                throw new InvalidDataException("Basis payload differs from bundle layout.");
        }
        if (info.Encoding == "etc1s")
        {
            Etc1sTranscoder.Transcode(plan.CacheEncoding, source, plan.StorageLevels, output);
            return;
        }
        if (plan.CacheEncoding != "rgba4444")
        {
            BasisTranscoder.Transcode(plan.CacheEncoding, source, plan.StorageLevels, output);
            return;
        }
        using var scratch = AssetTextureCodec.ScratchFor(source);
        for (int i = 0; i < plan.StorageLevels.Length; i++)
        {
            var mip = plan.StorageLevels[i];
            AssetTextureCodec.Decode(info.Encoding, true, source.Bytes.Span, info.Mips[i], i, output.Slice((int)mip.Offset, mip.Length), scratch);
        }
    }

    private static PreparedTexture PrepareLayout(TexturePlan plan, ResourcePayload payload)
    {
        string from = plan.StorageEncoding, to = plan.UploadEncoding;
        if (from == to) return new(to, plan.UploadLevels, payload.Bytes, plan.Native);

        if (ReferenceEquals(plan.StorageLevels, plan.UploadLevels))
        {
            var data = payload.TakeUploadBytes(plan.UploadLength);
            foreach (var mip in plan.StorageLevels)
            {
                var pixels = data.Span.Slice((int)mip.Offset, mip.Length);
                if (from == "rgba8888") SwapRedBlue(pixels);
                else
                {
                    var words = MemoryMarshal.Cast<byte, ushort>(pixels);
                    // Storage and the driver-facing layout both use little-endian packed words.
                    if (!BitConverter.IsLittleEndian) BinaryPrimitives.ReverseEndianness(words, words);
                    ReorderWords(words, to);
                    if (!BitConverter.IsLittleEndian) BinaryPrimitives.ReverseEndianness(words, words);
                }
            }
            return new(to, plan.UploadLevels, data, plan.Native);
        }

        var source = payload.Bytes;
        var expanded = payload.TakeUploadBytes(plan.UploadLength, preserveContents: false);
        bool inPlace = source.Span.Overlaps(expanded.Span);
        if (inPlace)
        {
            // Compact gaps toward byte zero in physical order before expanding in the opposite direction.
            for (int index = 0; index < plan.StorageLevels.Length; index++)
            {
                int i = plan.PhysicalOrder?[index] ?? index;
                var mip = plan.StorageLevels[i];
                int packedOffset = (int)plan.UploadLevels[i].Offset / 2;
                if (mip.Offset != packedOffset)
                    source.Span.Slice((int)mip.Offset, mip.Length).CopyTo(expanded.Span[packedOffset..]);
            }
        }
        for (int index = plan.StorageLevels.Length - 1; index >= 0; index--)
        {
            int i = plan.PhysicalOrder?[index] ?? index;
            var mip = plan.StorageLevels[i];
            var target = plan.UploadLevels[i];
            var pixels = inPlace ? expanded.Span.Slice((int)target.Offset / 2, mip.Length) : source.Span.Slice((int)mip.Offset, mip.Length);
            var words = MemoryMarshal.Cast<byte, ushort>(pixels);
            var dest = expanded.Span.Slice((int)target.Offset, target.Length);
            // Read each word before writing its expanded pixel, including when the spans overlap.
            Expand(words, dest, from, to == "bgra8888", fromLittleEndianBytes: true);
        }
        return new(to, plan.UploadLevels, expanded, plan.Native);
    }

    private static void ReorderWords(Span<ushort> words, string layout)
    {
        switch (layout)
        {
            case "argb1555":
                for (int i = 0; i < words.Length; i++) words[i] = (ushort)((words[i] >> 1) | (words[i] << 15));
                break;
            case "argb4444":
                for (int i = 0; i < words.Length; i++)
                    words[i] = (ushort)((words[i] >> 4) | (words[i] << 12));
                break;
            case "bgra4444":
                for (int i = 0; i < words.Length; i++)
                {
                    int w = words[i];
                    words[i] = (ushort)((w & 0x0F0F) | ((w & 0x00F0) << 8) | ((w & 0xF000) >> 8));
                }
                break;
            case "bgr565":
                for (int i = 0; i < words.Length; i++)
                {
                    int w = words[i];
                    words[i] = (ushort)((w & 0x07E0) | ((w & 31) << 11) | (w >> 11));
                }
                break;
            default: throw new InvalidOperationException("Unsupported packed pixel layout.");
        }
    }

    internal static byte[] ExpandPackedPixels(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int count = checked(width * height);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixels.Length, count);
        string encoding = format switch
        {
            PixelFormat.kPixelFormat_RGB565 => "rgb565",
            PixelFormat.kPixelFormat_RGBA5551 => "rgba5551",
            PixelFormat.kPixelFormat_RGBA4444 => "rgba4444",
            _ => throw new NotSupportedException($"Unsupported packed pixel format: {format}.")
        };
        byte[] result = GC.AllocateUninitializedArray<byte>(checked(count * 4));
        Expand(pixels[..count], result, encoding, false);
        return result;
    }

    private static void Expand(ReadOnlySpan<ushort> source, Span<byte> dest, string encoding, bool bgra, bool fromLittleEndianBytes = false)
    {
        int red = bgra ? 2 : 0, blue = 2 - red;
        for (int i = source.Length - 1; i >= 0; i--)
        {
            int word = !BitConverter.IsLittleEndian && fromLittleEndianBytes
                ? BinaryPrimitives.ReverseEndianness(source[i]) : source[i];
            int offset = i * 4;
            if (encoding == "rgb565")
            {
                int r = word >> 11, g = (word >> 5) & 63, b = word & 31;
                dest[offset + red] = (byte)((r << 3) | (r >> 2));
                dest[offset + 1] = (byte)((g << 2) | (g >> 4));
                dest[offset + blue] = (byte)((b << 3) | (b >> 2));
                dest[offset + 3] = 255;
            }
            else if (encoding == "rgba5551")
            {
                dest[offset + red] = ExpandFive(word >> 11);
                dest[offset + 1] = ExpandFive(word >> 6);
                dest[offset + blue] = ExpandFive(word >> 1);
                dest[offset + 3] = (byte)((word & 1) * 255);
            }
            else
            {
                dest[offset + red] = AssetTextureCodec.ExpandNibble(word >> 12);
                dest[offset + 1] = AssetTextureCodec.ExpandNibble(word >> 8);
                dest[offset + blue] = AssetTextureCodec.ExpandNibble(word >> 4);
                dest[offset + 3] = AssetTextureCodec.ExpandNibble(word);
            }
        }
    }

    internal static byte ExpandFive(int value) => (byte)(((value & 31) << 3) | ((value & 31) >> 2));

    internal static void SwapRedBlue(Span<byte> pixels)
    {
        for (int i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
    }

    internal static DeviceImage Upload(IGraphicsDriver driver, PreparedTexture texture)
    {
        if (texture.Native) return UploadNative((IAssetTextureDriver)driver, texture);
        var mip = texture.Levels[0];
        var pixels = texture.Data.Slice((int)mip.Offset, mip.Length);
        var image = driver.CreateImage(mip.Width, mip.Height);
        try
        {
            byte[] bytes = MemoryMarshal.TryGetArray(pixels, out var segment) && segment.Offset == 0 && segment.Count == segment.Array.Length
                ? segment.Array : pixels.ToArray();
            driver.SetImageData(image, null, bytes);
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    internal static DeviceImage UploadNative(IAssetTextureDriver driver, PreparedTexture texture)
        => driver.CreateAssetTexture(texture.Encoding, texture.Levels, texture.Data);
}
