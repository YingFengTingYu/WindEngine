namespace WindEngine.Graphics.Imaging;

/// <summary>Non-owning region in parent-relative texels. Disposing it never releases its parent.</summary>
public sealed class ImageView(Image parent, int x, int y, int width, int height)
    : Image(parent, x, y, width, height)
{
    private bool disposed;
    public override bool IsDisposed => disposed || base.IsDisposed;
    public override void Dispose() => disposed = true;
}
