using WindEngine.Imaging;

namespace WindEngine;

/// <summary>CPU image with explicit upload. A borrowed texture expires on mutation or disposal.</summary>
public sealed class MemoryImage : Image
{
    private DeviceImage uploaded;
    public PixelBuffer Buffer { get; private set; }
    public int[] Bits => Buffer?.Pixels;
    public override int TextureWidth => Buffer?.Width ?? 0;
    public override int TextureHeight => Buffer?.Height ?? 0;
    public override bool IsDisposed => Buffer == null;
    public override ImageDataLocation DataLocation => IsDisposed ? ImageDataLocation.None : ImageDataLocation.Cpu;

    public MemoryImage() { }
    public MemoryImage(int width, int height) => Create(width, height);

    public void Create(int width, int height)
    {
        var buffer = new PixelBuffer(width, height);
        MarkBitsChanged();
        Reset(width, height);
        Buffer = buffer;
    }

    /// <summary>Call after editing Bits or Buffer, before requesting the next upload.</summary>
    public void MarkBitsChanged()
    {
        uploaded?.Dispose();
        uploaded = null;
    }

    public DeviceImage GetTexture(IGraphicsDriver driver)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (uploaded is { IsDisposed: false } && ReferenceEquals(driver, uploaded.GraphicsDriver)) return uploaded;
        MarkBitsChanged();
        var texture = driver.CreateImage(TextureWidth, TextureHeight);
        try
        {
            Buffer.Upload(driver, texture);
            texture.SetInvScale(InvScale);
            return uploaded = texture;
        }
        catch { texture.Dispose(); throw; }
    }

    public override void SetInvScale(float invScale)
    {
        base.SetInvScale(invScale);
        uploaded?.SetInvScale(InvScale);
    }

    public override void Dispose()
    {
        MarkBitsChanged();
        Buffer = null;
    }
}
