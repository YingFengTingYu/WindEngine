using WindEngine.Resources.Loading;

namespace WindEngine.Resources;

/// <summary>Owns one lease per concrete resource version until the group is disposed on its creating thread.</summary>
public sealed class ResourceLeaseGroup : IDisposable
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly HashSet<ResourceEntry> retained = new();
    private readonly List<IDisposable> leases = new();
    private CancellationTokenSource lifetime;
    private bool disposed;

    public int Count => leases.Count;

    public T Load<T>(ResourceRef<T> reference) where T : class
    {
        CheckActive();
        BclCompat.ThrowIfNull(reference);
        if (retained.Contains(reference.Entry)) return reference.Value;
        return Own(reference.Load());
    }

    /// <summary>Transfers a lease to this group. The caller must no longer dispose it.</summary>
    public T Own<T>(ResourceLease<T> lease) where T : class
    {
        CheckActive();
        BclCompat.ThrowIfNull(lease);
        T value = lease.Value;
        if (retained.Add(lease.Entry)) leases.Add(lease);
        else if (!leases.Contains(lease)) lease.Dispose();
        return value;
    }

    public Task<T> LoadAsync<T>(ResourceRef<T> reference, CancellationToken cancellation = default) where T : class =>
        LoadAsync(reference, ResourceLoadPriority.Normal, cancellation);

    public async Task<T> LoadAsync<T>(ResourceRef<T> reference, ResourceLoadPriority priority,
        CancellationToken cancellation = default) where T : class
    {
        CheckActive();
        BclCompat.ThrowIfNull(reference);
        lifetime ??= new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellation);
        return await reference.Manager.LoadAsync<T, T>(reference, priority, linked.Token, Own).ConfigureAwait(false);
    }

    private void CheckActive()
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (owner != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Use the lease group on its owning thread.");
    }

    public void Dispose()
    {
        if (disposed) return;
        CheckActive();
        disposed = true;
        var cleanup = new DisposalBatch();
        if (lifetime != null) cleanup.Run(lifetime.Cancel);
        cleanup.Dispose(lifetime);
        for (int i = leases.Count - 1; i >= 0; i--) cleanup.Dispose(leases[i]);
        leases.Clear();
        retained.Clear();
        cleanup.ThrowIfFailed();
    }
}
