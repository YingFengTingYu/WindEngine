using SDL;
using static SDL.SDL3;
using System.Runtime.InteropServices;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Textures;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Pixels;

namespace WindEngine.Graphics.SDLGPU
{
    internal sealed unsafe class SdlGpuImage(SdlGpuGraphicsDriver owner, int width, int height, bool target, bool multisampled)
        : DeviceImage(owner, width, height, target, multisampled)
    {
        internal SDL_GPUTexture* Texture;
        internal SDL_GPUTexture* Multisample;
        internal SDL_GPUTexture* Depth;
        internal bool Storage;
        internal bool Compressed;
        internal bool Initialized;
        internal SDL_GPUSampleCount Samples => Multisample == null ? SDL_GPUSampleCount.SDL_GPU_SAMPLECOUNT_1 : SDL_GPUSampleCount.SDL_GPU_SAMPLECOUNT_4;
        protected override void ReleaseResource() => owner.Release(this);
    }

    public sealed unsafe partial class SdlGpuGraphicsDriver
    {
        internal const SDL_GPUTextureFormat ColorFormat = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM;
        internal const SDL_GPUTextureFormat DepthFormat = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_D32_FLOAT;
        private const SDL_GPUTextureUsageFlags Sampled = SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER;
        private const SDL_GPUTextureUsageFlags ColorTarget = SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET;
        internal const SDL_GPUTextureUsageFlags StorageUsage = Sampled | SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COMPUTE_STORAGE_WRITE;
        private SDL_GPUTransferBuffer* uploadBuffer;
        private uint uploadCapacity;
        private const SDL_GPUSampleCount Four = SDL_GPUSampleCount.SDL_GPU_SAMPLECOUNT_4;

        public override DeviceImage CreateImage(int width, int height) => host.IsRenderThread
            ? Allocate(width, height) : host.InvokeOnRenderThread(() => Allocate(width, height));
        public DeviceImage CreateRenderTarget(int width, int height) => Allocate(width, height, target: true);

        public DeviceImage? TryCreateMultisampleRenderTarget(int width, int height)
        {
            CheckThread();
            if (!SDL_GPUTextureSupportsSampleCount(Device, ColorFormat, Four) || !SDL_GPUTextureSupportsSampleCount(Device, DepthFormat, Four))
            {
                return null;
            }

            try { return Allocate(width, height, target: true, multisampled: true); }
            catch (InvalidOperationException) { return null; }
        }

        internal SdlGpuImage Allocate(int width, int height, bool target = false, bool multisampled = false,
            bool storage = false, SDL_GPUTextureFormat format = ColorFormat, int levels = 1)
        {
            CheckThread();
            ValidateSize(width, height);
            SdlGpuImage image = new(this, width, height, target, multisampled) { Storage = storage, Compressed = format != ColorFormat };
            images.Add(image);
            try
            {
                image.Texture = CreateTexture(width, height, format, storage ? StorageUsage : target ? Sampled | ColorTarget : Sampled, levels: levels);
                if (multisampled)
                {
                    image.Multisample = CreateTexture(width, height, format, ColorTarget, Four);
                }

                return image;
            }
            catch
            {
                image.Dispose();
                throw;
            }
        }

        private SDL_GPUTexture* CreateTexture(int width, int height, SDL_GPUTextureFormat format, SDL_GPUTextureUsageFlags usage,
            SDL_GPUSampleCount samples = SDL_GPUSampleCount.SDL_GPU_SAMPLECOUNT_1, int levels = 1)
        {
            SDL_GPUTextureCreateInfo info = new()
            {
                type = SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D,
                format = format,
                usage = usage,
                width = (uint)width,
                height = (uint)height,
                layer_count_or_depth = 1,
                num_levels = (uint)levels,
                sample_count = samples
            };
            SDL_GPUTexture* texture = SDL_CreateGPUTexture(Device, &info);
            if (texture == null)
            {
                throw Error("create texture");
            }

            return texture;
        }

        internal void Release(SdlGpuImage image)
        {
            if (!disposed && !host.IsRenderThread)
            {
                host.InvokeOnRenderThread(() => Release(image));
                return;
            }
            if (!images.Contains(image))
            {
                return;
            }

            try
            {
                if (!disposed)
                {
                    FlushDraws();
                }
            }
            finally
            {
                images.Remove(image);
                if (image.Depth != null)
                {
                    SDL_ReleaseGPUTexture(Device, image.Depth);
                }

                if (image.Multisample != null)
                {
                    SDL_ReleaseGPUTexture(Device, image.Multisample);
                }

                if (image.Texture != null)
                {
                    SDL_ReleaseGPUTexture(Device, image.Texture);
                }
            }
        }

        public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
        {
            byte[] rgba = PixelConverter.ExpandPackedPixels(pixels, width, height, format);
            if (!host.IsRenderThread)
            {
                return host.InvokeOnRenderThread(() => CreatePackedImage(width, height, rgba));
            }

            return CreatePackedImage(width, height, rgba);
        }

        private DeviceImage CreatePackedImage(int width, int height, byte[] rgba)
        {
            SdlGpuImage image = Allocate(width, height);
            try
            {
                Upload(image, new Rect(0, 0, width, height), rgba);
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        public bool ConsumesUploadBeforeReturn => true;
        public bool NeedsAssetPixelSource(string encoding) => false;
        public int MaxAssetTextureWidth => 8192;
        public int MaxAssetTextureHeight => 8192;

        private static SDL_GPUTextureFormat AssetFormat(string encoding) => encoding switch
        {
            "rgba8888" => ColorFormat,
            "bc1" => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_BC1_RGBA_UNORM,
            "bc2" => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_BC2_RGBA_UNORM,
            "bc3" => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_BC3_RGBA_UNORM,
            "bc4" => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_BC4_R_UNORM,
            "bc5" => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_BC5_RG_UNORM,
            "bc6h-ufloat" => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_BC6H_RGB_UFLOAT,
            "bc6h-sfloat" => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_BC6H_RGB_FLOAT,
            "bc7" => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_BC7_RGBA_UNORM,
            _ when TextureFormatInfo.TryAstc(encoding, out int index, out bool hdr) =>
                (hdr ? SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_ASTC_4x4_FLOAT : SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_ASTC_4x4_UNORM) + index,
            _ => default
        };

        public bool SupportsAssetTexture(string encoding, IReadOnlyList<AssetMip> mips)
        {
            SDL_GPUTextureFormat format = AssetFormat(encoding);
            return !disposed && format != default && mips.Count > 0 &&
                SDL_GPUTextureSupportsFormat(Device, format, SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D, Sampled);
        }

        public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<AssetMip> mips, ReadOnlyMemory<byte> data)
        {
            if (!host.IsRenderThread)
            {
                return host.InvokeOnRenderThread(() => CreateAssetTexture(encoding, mips, data));
            }

            if (!SupportsAssetTexture(encoding, mips))
            {
                throw new NotSupportedException(encoding);
            }

            SdlGpuImage image = Allocate(mips[0].Width, mips[0].Height, format: AssetFormat(encoding), levels: mips.Count);
            try
            {
                var layout = TextureFormatInfo.Get(encoding);
                for (int i = 0; i < mips.Count; i++)
                {
                    AssetMip mip = mips[i];
                    var (pitch, length) = layout.Measure(mip.Width, mip.Height);
                    if (pitch != mip.RowPitch || length != mip.Length || mip.Width != Math.Max(1, image.Width >> i) ||
                        mip.Height != Math.Max(1, image.Height >> i))
                    {
                        throw new ArgumentException("Invalid mip layout.", nameof(mips));
                    }

                    Upload(image, new Rect(0, 0, mip.Width, mip.Height), data.Span.Slice(checked((int)mip.Offset), length), (uint)i);
                }
                return image.AccountMipChain(mips);
            }
            catch { image.Dispose(); throw; }
        }

        protected override void WriteDeviceImage(DeviceImage image, Rect destination, Array data)
        {
            if (!host.IsRenderThread)
            {
                host.InvokeOnRenderThread(() => WriteDeviceImage(image, destination, data));
                return;
            }
            FlushDraws();
            SdlGpuImage target = (SdlGpuImage)image;
            if (target.Compressed)
            {
                // Keep the same image and atlas views when an edit makes a block texture mutable.
                SDL_GPUTexture* original = target.Texture;
                target.Texture = Decompress(target, new Rect(0, 0, target.PixelWidth, target.PixelHeight));
                target.Compressed = false;
                target.SetStorageBytes((long)target.PixelWidth * target.PixelHeight * 4);
                SDL_ReleaseGPUTexture(Device, original);
            }
            Upload(target, destination, ToRgba(data, destination));
        }

        private SDL_GPUTexture* Decompress(SdlGpuImage image, Rect rect)
        {
            // Downloading a compressed texture directly would return blocks instead of RGBA pixels.
            SDL_GPUCommandBuffer* command = Commands;
            SDL_GPUTexture* rgba = CreateTexture(rect.Width, rect.Height, ColorFormat, ColorTarget | Sampled);
            SDL_GPUBlitInfo blit = new()
            {
                source = new() { texture = image.Texture, x = (uint)rect.X, y = (uint)rect.Y, w = (uint)rect.Width, h = (uint)rect.Height },
                destination = new() { texture = rgba, w = (uint)rect.Width, h = (uint)rect.Height },
                load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_DONT_CARE,
                filter = SDL_GPUFilter.SDL_GPU_FILTER_NEAREST
            };
            SDL_BlitGPUTexture(command, &blit);
            return rgba;
        }

        private static SDL_GPUTextureRegion Region(SdlGpuImage image, Rect rect, uint level = 0) => new()
        {
            texture = image.Texture,
            x = (uint)rect.X,
            y = (uint)rect.Y,
            w = (uint)rect.Width,
            h = (uint)rect.Height,
            d = 1,
            mip_level = level
        };

        private void Upload(SdlGpuImage image, Rect rect, ReadOnlySpan<byte> data, uint level = 0)
        {
            SDL_GPUTextureRegion region = Region(image, rect, level);
            Transfer(data, default, &region, null, false);
            image.Initialized = true;
        }

        protected override void ReadDeviceImage(DeviceImage image, Rect rect, int[] data)
        {
            if (!host.IsRenderThread)
            {
                host.InvokeOnRenderThread(() => ReadDeviceImage(image, rect, data));
                return;
            }
            FlushDraws();
            SdlGpuImage source = (SdlGpuImage)image;
            SDL_GPUTextureRegion region = Region(source, rect);
            int count = checked(rect.Width * rect.Height);
            Span<int> pixels = data.Length >= count ? data.AsSpan(0, count) : new int[count];
            if (source.Compressed)
            {
                region.texture = Decompress(source, rect);
                region.x = region.y = 0;
            }
            try
            {
                Transfer(default, MemoryMarshal.AsBytes(pixels), &region, null, false);
            }
            finally
            {
                if (source.Compressed)
                {
                    SDL_ReleaseGPUTexture(Device, region.texture);
                }
            }
            if (data.Length < count)
            {
                pixels[..data.Length].CopyTo(data);
            }
        }

        internal SDL_GPUBuffer* CreateBuffer(SDL_GPUBufferUsageFlags usage, int size)
        {
            CheckThread();
            SDL_GPUBufferCreateInfo info = new() { size = checked((uint)size), usage = usage };
            SDL_GPUBuffer* buffer = SDL_CreateGPUBuffer(Device, &info);
            if (buffer == null)
            {
                throw Error("create buffer");
            }

            return buffer;
        }

        internal void UploadBuffer(SDL_GPUBuffer* buffer, ReadOnlySpan<byte> bytes, bool cycle = false)
        {
            SDL_GPUBufferRegion region = new() { buffer = buffer, size = (uint)bytes.Length };
            Transfer(bytes, default, null, &region, cycle);
        }

        internal void DownloadBuffer(SDL_GPUBuffer* buffer, Span<byte> destination)
        {
            SDL_GPUBufferRegion region = new() { buffer = buffer, size = (uint)destination.Length };
            Transfer(default, destination, null, &region, false);
        }

        private void Transfer(ReadOnlySpan<byte> upload, Span<byte> download, SDL_GPUTextureRegion* image, SDL_GPUBufferRegion* buffer, bool cycle)
        {
            SDL_GPUCommandBuffer* command = Commands;
            bool read = !download.IsEmpty;
            SDL_GPUTransferBufferCreateInfo info = new()
            {
                usage = read ? SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_DOWNLOAD : SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_UPLOAD,
                size = (uint)(read ? download.Length : upload.Length)
            };
            // Reuse the staging allocation for typical batches. Cycling preserves earlier
            // copies in the same command buffer. Large, infrequent uploads stay transient.
            bool reusable = !read && info.size <= 1024 * 1024;
            SDL_GPUTransferBuffer* transfer = null;
            if (reusable && info.size <= uploadCapacity)
            {
                transfer = uploadBuffer;
            }
            else
            {
                transfer = SDL_CreateGPUTransferBuffer(Device, &info);
                if (transfer == null)
                {
                    throw Error("create transfer buffer");
                }

                if (reusable)
                {
                    if (uploadBuffer != null)
                    {
                        SDL_ReleaseGPUTransferBuffer(Device, uploadBuffer);
                    }

                    uploadBuffer = transfer;
                    uploadCapacity = info.size;
                }
            }
            try
            {
                if (!read)
                {
                    nint mapped = SDL_MapGPUTransferBuffer(Device, transfer, reusable);
                    if (mapped == 0)
                    {
                        throw Error("map upload");
                    }

                    upload.CopyTo(new Span<byte>((void*)mapped, upload.Length));
                    SDL_UnmapGPUTransferBuffer(Device, transfer);
                }
                SDL_GPUCopyPass* pass = SDL_BeginGPUCopyPass(command);
                if (pass == null)
                {
                    throw Error("begin copy");
                }

                if (image != null)
                {
                    SDL_GPUTextureTransferInfo location = new() { transfer_buffer = transfer };
                    if (read)
                    {
                        SDL_DownloadFromGPUTexture(pass, image, &location);
                    }
                    else
                    {
                        SDL_UploadToGPUTexture(pass, &location, image, cycle);
                    }
                }
                else
                {
                    SDL_GPUTransferBufferLocation location = new() { transfer_buffer = transfer };
                    if (read)
                    {
                        SDL_DownloadFromGPUBuffer(pass, buffer, &location);
                    }
                    else
                    {
                        SDL_UploadToGPUBuffer(pass, &location, buffer, cycle);
                    }
                }
                SDL_EndGPUCopyPass(pass);
                if (!read)
                {
                    return;
                }

                commands = null;
                SDL_GPUFence* fence = SDL_SubmitGPUCommandBufferAndAcquireFence(command);
                if (fence == null)
                {
                    throw Error("submit readback");
                }

                try
                {
                    if (!SDL_WaitForGPUFences(Device, true, &fence, 1))
                    {
                        throw Error("wait for readback");
                    }
                }
                finally { SDL_ReleaseGPUFence(Device, fence); }
                nint source = SDL_MapGPUTransferBuffer(Device, transfer, false);
                if (source == 0)
                {
                    throw Error("map readback");
                }

                new ReadOnlySpan<byte>((void*)source, download.Length).CopyTo(download);
                SDL_UnmapGPUTransferBuffer(Device, transfer);
            }
            finally
            {
                if (!reusable)
                {
                    SDL_ReleaseGPUTransferBuffer(Device, transfer);
                }
            }
        }
    }
}
