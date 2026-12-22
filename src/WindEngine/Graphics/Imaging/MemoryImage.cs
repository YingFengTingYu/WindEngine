using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.Imaging;

/// <summary>Edits the image's premultiplied ARGB pixels for the duration of the call.</summary>
public delegate void PixelEditor(Span<int> pixels);

/// <summary>Owns CPU pixels and one cached upload. Textures returned by GetTexture are borrowed.</summary>
public sealed class MemoryImage : Image
{
    private DeviceImage uploaded;
    private PixelBuffer buffer;
    private bool editing;

    public MemoryImage(int width, int height) : base(width, height) => buffer = new(width, height);
    public override bool IsDisposed => buffer == null;
    public override bool IsResident => uploaded is { IsDisposed: false };
    public override ImageDataLocation DataLocation => IsDisposed ? ImageDataLocation.None : ImageDataLocation.Cpu;
    public ReadOnlySpan<int> Pixels => GetBuffer().Pixels;

    private PixelBuffer GetBuffer() => buffer ?? throw new ObjectDisposedException(nameof(MemoryImage));

    private void InvalidateUpload()
    {
        if (editing) throw new InvalidOperationException("Finish editing the image first.");
        var previous = uploaded;
        uploaded = null;
        previous?.Dispose();
    }

    /// <summary>Replaces the pixels and invalidates all views of the old storage.</summary>
    public void Recreate(int width, int height)
    {
        BclCompat.ThrowIfDisposed(IsDisposed, this);
        var next = new PixelBuffer(width, height);
        InvalidateUpload();
        Reset(width, height);
        buffer = next;
    }

    /// <summary>Provides scoped access to top-down premultiplied ARGB. A partial edit also invalidates the cache.</summary>
    public void EditPixels(PixelEditor edit)
    {
        BclCompat.ThrowIfNull(edit);
        var destination = GetBuffer();
        InvalidateUpload();
        editing = true;
        try { edit(destination.Pixels); }
        finally { editing = false; }
    }

    public void SetPixels(ReadOnlySpan<int> pixels)
    {
        var destination = GetBuffer();
        if (pixels.Length != destination.Pixels.Length) throw new ArgumentException("Expected a full image.", nameof(pixels));
        InvalidateUpload();
        pixels.CopyTo(destination.Pixels);
    }

    public DeviceImage GetTexture(IGraphicsDriver driver)
    {
        BclCompat.ThrowIfNull(driver);
        var source = GetBuffer();
        if (uploaded is { IsDisposed: false } && ReferenceEquals(driver.RenderDevice, uploaded.GraphicsDriver.RenderDevice))
        {
            if (uploaded.Width != Width || uploaded.Height != Height) uploaded.SetLogicalSize(Width, Height);
            return uploaded;
        }
        InvalidateUpload();
        var texture = driver.CreateImage(PixelWidth, PixelHeight);
        try
        {
            source.Upload(driver, texture);
            texture.SetLogicalSize(Width, Height);
            return uploaded = texture;
        }
        catch { texture.Dispose(); throw; }
    }

    private protected override void PrepareSizeChange(int width, int height)
    {
        if (uploaded is { IsDisposed: false }) uploaded.SetLogicalSize(width, height);
    }

    public override void Dispose()
    {
        InvalidateUpload();
        buffer = null;
    }
}
