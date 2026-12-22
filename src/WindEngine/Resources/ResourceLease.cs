#nullable enable annotations
namespace WindEngine.Resources;

public sealed class ResourceLease<T> : IDisposable where T : class
{
    private ResourceRef<T>? reference;
    internal ResourceLease(ResourceRef<T> reference) => this.reference = reference;
    internal ResourceEntry Entry => (reference ?? throw new ObjectDisposedException(nameof(ResourceLease<T>))).Entry;
    public T Value => (this.reference ?? throw new ObjectDisposedException(nameof(ResourceLease<T>))).Value;

    public void Dispose()
    {
        if (this.reference == null)
        {
            return;
        }

        if (!this.reference.Manager.IsDisposed)
        {
            this.reference.Manager.CheckThread();
        }

        ResourceRef<T> old = this.reference;
        this.reference = null;
        old.Manager.ForgetLease(old.Entry, this);
        old.Manager.Release(old.Entry);
    }
}
