#nullable enable annotations
using WindEngine.App;
using WindEngine.Resources;
using WindEngine.Resources.Loading;

namespace WindEngine.Assets.Delivery;

public enum ResourceReadyStage { Delivery, Preparing, Finalizing, Ready }

/// <summary>Delivery counts bytes. Local progress counts finalized resources and the final owning lease.</summary>
public readonly record struct ResourceReadyProgress(ResourceReadyStage Stage, AssetDownloadProgress Download,
    int LoadedCount, int TotalCount)
{
    public double Fraction => Stage switch
    {
        ResourceReadyStage.Delivery => Download.Fraction * .5,
        ResourceReadyStage.Ready => 1,
        _ => .5 + .5 * LoadedCount / (TotalCount + 1.0)
    };
}

public sealed partial class AssetDownloadPlan
{
    private sealed class ReadyObserver(IProgress<ResourceReadyProgress>? observer) : IProgress<AssetDownloadProgress>
    {
        private AssetDownloadProgress download;
        private int loaded, total;

        public void Report(AssetDownloadProgress value)
        {
            download = value;
            observer?.Report(new(ResourceReadyStage.Delivery, value, 0, 0));
        }

        internal void Loaded(int count, int length)
        {
            loaded = count;
            total = length;
            observer?.Report(new(count == 0 ? ResourceReadyStage.Preparing : ResourceReadyStage.Finalizing,
                download, count, length));
        }

        internal ResourceLease<T> Ready<T>(ResourceLease<T> lease) where T : class
        {
            observer?.Report(new(ResourceReadyStage.Ready, download, loaded, total));
            return lease;
        }
    }

    /// <summary>Execute this plan, then load one mounted resource and its dependencies using the application scheduler.</summary>
    public async Task<ResourceLease<T>> LoadAsync<T>(ResourceRef<T> reference, IProgress<ResourceReadyProgress>? progress = null,
        CancellationToken cancellation = default, AssetDownloadOptions? options = null,
        ResourceLoadPriority priority = ResourceLoadPriority.Normal) where T : class
    {
        BclCompat.ThrowIfNull(reference);
        var manager = reference.Manager;
        manager.CheckThread();
        ResourceManager.CheckPriority(priority);
        var loop = manager.OwnerLoop ?? AppLoop.Current
            ?? throw new InvalidOperationException("Start delivery on the application loop.");
        long revision = manager.SelectionRevision;
        var observer = new ReadyObserver(progress);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, loop.Lifetime);
        var token = linked.Token;
        await ExecuteAsync(observer, token, options).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        // Never abandon an owning lease when the caller cancels after the transfer.
        return await loop.InvokeAsync<Task<ResourceLease<T>>>(() =>
        {
            token.ThrowIfCancellationRequested();
            if (revision != manager.SelectionRevision)
                throw new OperationCanceledException("Resource selection changed during delivery.");
            return manager.LoadAsync<T, ResourceLease<T>>(reference, priority, token, observer.Ready, observer.Loaded);
        }, token).Unwrap().WaitAsync(loop.Lifetime).ConfigureAwait(false);
    }
}
