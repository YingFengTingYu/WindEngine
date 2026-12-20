using System.Buffers.Binary;
using System.Runtime.InteropServices;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Textures;

internal delegate void ReadTextureRegion(Rect region, Span<byte> destination);

// Children keep this logical parent when an immutable backing texture is replaced.
internal sealed class AssetImage : Image, IImagePixelSource
{
    // Preserve physical dimensions while storage is absent, including padded content and nested views.
    private sealed class EmptyPage(int width, int height) : Image(width, height)
    {
        public override void Dispose() { }
    }

    private ReadTextureRegion readSource;
    private Func<DeviceImage> restore;
    private readonly bool compressed;
    private bool disposed, restoring, uploaded;
    private readonly GraphicsMemory memory;
    internal IGraphicsDriver Driver { get; }
    internal long LastUse { get; set; }
    internal Resources.ResourceLoadStatistics Statistics { get; set; }
    internal LinkedListNode<AssetImage> Node { get; private set; }
    internal TextureResidency Policy { get; private set; } = TextureResidency.Pinned;

    internal AssetImage(DeviceImage owner, int width, int height, ReadTextureRegion reload, bool compressed = false)
        : this(owner.GraphicsDriver, owner, width, height, reload, compressed, null, TextureResidency.Pinned) { }

    internal AssetImage(IGraphicsDriver driver, Image owner, int width, int height, ReadTextureRegion reload,
        bool compressed, Func<DeviceImage> restore, TextureResidency policy) : base(owner, 0, 0, width, height)
    {
        Driver = driver;
        memory = driver.RenderDevice.Memory;
        readSource = reload;
        this.compressed = compressed;
        this.restore = restore;
        Policy = policy;
        uploaded = owner is DeviceImage;
        if (restore != null && owner is DeviceImage device) Attach(device);
    }

    internal static AssetImage Deferred(IGraphicsDriver driver, int storageWidth, int storageHeight, int width,
        int height, ReadTextureRegion reload, bool compressed, Func<DeviceImage> restore)
        => new(driver, new EmptyPage(storageWidth, storageHeight), width, height, reload, compressed, restore, TextureResidency.OnDemand);

    private void Attach(DeviceImage device)
    {
        device.ReloadOwner = this;
        if (Policy == TextureResidency.Pinned) return;
        Node ??= new(this);
        memory.Touch(this);
    }

    internal DeviceImage Acquire()
    {
        if (ParentImage is DeviceImage active)
        {
            if (Node != null) memory.Touch(this);
            return active;
        }
        if (restoring) throw new InvalidOperationException("Recursive texture restoration.");
        if (disposed || restore == null) throw new ObjectDisposedException(nameof(AssetImage));
        restoring = true;
        var stats = Statistics;
        var start = stats?.Start();
        try
        {
            var replacement = restore();
            if (replacement.PixelWidth != TextureWidth || replacement.PixelHeight != TextureHeight)
            {
                replacement.Dispose();
                throw new InvalidDataException("Texture size changed while the asset was unloaded.");
            }
            ReplaceParent(replacement);
            Attach(replacement);
            if (uploaded) memory.Restored();
            if (stats != null && ReferenceEquals(stats, Statistics))
            {
                if (uploaded) stats.TextureRestorationCount++;
                if (start.HasValue)
                {
                    var duration = BclCompat.GetElapsedTime(start.Value);
                    if (uploaded) stats.TotalTextureRestorationTime += duration;
                    else stats.TotalDeferredUploadTime += duration;
                }
            }
            uploaded = true;
            return replacement;
        }
        finally { restoring = false; }
    }

    internal void ChangePolicy(TextureResidency policy)
    {
        if ((uint)policy > (uint)TextureResidency.OnDemand) throw new ArgumentOutOfRangeException(nameof(policy));
        if (policy == Policy) return;
        if (restore == null) throw new InvalidOperationException("Modified images cannot be reloaded.");
        if (policy == TextureResidency.Pinned)
        {
            Acquire();
            Unlink();
        }
        Policy = policy;
        if (ParentImage is DeviceImage device) Attach(device);
    }

    private void Unlink()
    {
        if (Node?.List is { } list) list.Remove(Node);
        Node = null;
    }

    internal void ForgetSource()
    {
        Unlink();
        restore = null;
        readSource = null;
        Policy = TextureResidency.Pinned;
        if (ParentImage is DeviceImage device) device.ReloadOwner = null;
    }

    internal long TryEvict()
    {
        if (ParentImage is not DeviceImage device || device.HasLock || device.IsRenderTarget ||
            Policy == TextureResidency.Pinned || restore == null || IsDisposed) return 0;
        var bytes = device.StorageBytes;
        Unlink();
        device.ReloadOwner = null;
        ReplaceParent(new EmptyPage(device.PixelWidth, device.PixelHeight));
        device.Dispose();
        if (Statistics != null) Statistics.TextureEvictionCount++;
        return bytes;
    }

    public override bool IsDisposed => disposed || memory.Detached || base.IsDisposed;

    internal override IImagePixelSource PixelSource
    {
        get
        {
            if (compressed) throw new NotSupportedException("A block-compressed asset texture does not expose CPU pixels.");
            return readSource == null ? null : this;
        }
    }

    void IImagePixelSource.Read(Rect region, Span<int> destination)
    {
        if (destination.IsEmpty) return;
        var pixels = destination[..Math.Min(destination.Length, checked(region.Width * region.Height))];
        readSource(region, MemoryMarshal.AsBytes(pixels));
        if (!BitConverter.IsLittleEndian) BclCompat.ReverseEndianness(pixels, pixels);
    }

    void IImagePixelSource.Write(Rect region, Array data)
    {
        var old = (DeviceImage)ParentImage;
        var driver = old.GraphicsDriver;
        int width = old.PixelWidth, height = old.PixelHeight;
        if (region.Width != width || region.Height != height)
        {
            var page = BclCompat.AllocateUninitializedArray<byte>(checked(width * height * 4));
            readSource(new Rect(0, 0, width, height), page);
            ImagePixels.CopyUpload(data, region, width, page);
            data = page;
        }

        var replacement = driver.CreateImage(width, height);
        try { driver.SetImageData(replacement, null, data); }
        catch { replacement.Dispose(); throw; }
        ForgetSource();
        ReplaceParent(replacement);
        old.Dispose();
    }

    public override void Dispose()
    {
        if (disposed) return;
        disposed = true;
        ForgetSource();
        ParentImage.Dispose();
    }
}
