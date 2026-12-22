using System.Diagnostics;
using WindEngine.Assets.Catalog;
using WindEngine.Resources;

namespace WindEngine.Assets.Delivery;

#if ILBACKPORT
// The legacy runtime has no System.IProgress<T>.
public interface IProgress<in T> { void Report(T value); }
#endif

public enum AssetTransferStage { Checking, Downloading, Retrying, Verifying, Ready }

/// <summary>ReadyBytes includes locally verified data and partial downloads. NetworkBytes counts actual traffic including retries.</summary>
public readonly record struct AssetDownloadProgress(AssetTransferStage Stage, string Bundle, int ReadyBundles,
    int TotalBundles, long ReadyBytes, long TotalBytes, long NetworkBytes, double BytesPerSecond)
{
    public double Fraction => TotalBytes == 0 ? (ReadyBundles == TotalBundles ? 1 : 0) : (double)ReadyBytes / TotalBytes;
}

public sealed record AssetDownloadOptions
{
    public int MaxConcurrency { get; init; } = 4;
    public int MaxRetries { get; init; } = 2;
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMilliseconds(250);
    /// <summary>Return false to prohibit network access, including retries, without affecting cache reads.</summary>
    public Func<bool>? AllowNetwork { get; init; }
}

internal sealed record DeliveryItem(AssetDelivery Package, AssetBundleInfo Bundle, bool Installed)
{
    internal bool Local;
    internal long Partial;
}

/// <summary>Frozen dependency selection with a point-in-time estimate. Keep the source catalogs open until execution ends.</summary>
public sealed partial class AssetDownloadPlan
{
    private readonly DeliveryItem[] items;
    private readonly object sync = new();
    private TimeSpan elapsed;
    private long? started;
    private readonly long[] positions;
    private long ready, received;
    private int count;
    private bool running;
    private TaskCompletionSource<bool>? paused;
    private IProgress<AssetDownloadProgress>? observer;
    private AssetDownloadProgress progress;
    internal AssetDownloadOptions Options { get; private set; } = new();
    public int BundleCount => items.Length;
    public long TotalBytes { get; }
    public long CachedBytes { get; }
    public long PartialBytes { get; }
    public long DownloadBytes => TotalBytes - CachedBytes - PartialBytes;
    public long RequiredDiskBytes => DownloadBytes;
    public AssetDownloadProgress Progress { get { lock (sync) return progress; } }
    public bool IsPaused { get { lock (sync) return paused != null; } }

    internal AssetDownloadPlan(DeliveryItem[] items)
    {
        this.items = items;
        positions = new long[items.Length];
        TotalBytes = items.Sum(i => i.Bundle.Length);
        CachedBytes = items.Where(i => i.Local).Sum(i => i.Bundle.Length);
        PartialBytes = items.Sum(i => i.Partial);
        Reset();
    }

    private void Reset()
    {
        ready = received = count = 0;
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            ready += positions[i] = item.Local ? item.Bundle.Length : item.Partial;
        }
        progress = new(AssetTransferStage.Checking, "", 0, items.Length, ready, TotalBytes, 0, 0);
    }

    public void Pause()
    {
        lock (sync)
        {
            paused ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (started is long start) elapsed += BclCompat.GetElapsedTime(start);
            started = null;
        }
    }

    public void Resume()
    {
        lock (sync)
        {
            paused?.TrySetResult(true);
            paused = null;
            if (running) started ??= Stopwatch.GetTimestamp();
        }
    }

    internal Task WaitAsync(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        lock (sync) return paused == null ? Task.CompletedTask : paused.Task.WaitAsync(cancellation);
    }

    internal void Report(int index, AssetTransferStage stage, long offset, int transferred = 0)
    {
        lock (sync)
        {
            ready += offset - positions[index];
            positions[index] = offset;
            received += transferred;
            if (stage == AssetTransferStage.Ready) count++;
            var active = started is long start ? elapsed + BclCompat.GetElapsedTime(start) : elapsed;
            progress = new(stage, items[index].Bundle.Name, count, items.Length, ready, TotalBytes,
                received, received / Math.Max(.001, active.TotalSeconds));
            observer?.Report(progress);
        }
    }

    public async Task ExecuteAsync(IProgress<AssetDownloadProgress>? progress = null,
        CancellationToken cancellation = default, AssetDownloadOptions? options = null)
    {
        options ??= new();
        if (options.MaxConcurrency < 1 || options.MaxRetries < 0 || options.RetryDelay < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options));
        cancellation.ThrowIfCancellationRequested();
        lock (sync)
        {
            if (running) throw new InvalidOperationException("This plan is already executing.");
            running = true;
            Options = options;
            observer = progress;
            elapsed = TimeSpan.Zero;
            started = paused == null ? Stopwatch.GetTimestamp() : null;
            Reset();
        }
        try
        {
            if (items.Length == 0)
            {
                lock (sync) this.progress = this.progress with { Stage = AssetTransferStage.Ready };
                progress?.Report(Progress);
                return;
            }
            await BclCompat.ForEachAsync(Enumerable.Range(0, items.Length).ToArray(),
                new ParallelOptions { MaxDegreeOfParallelism = options.MaxConcurrency, CancellationToken = cancellation },
                async (i, token) =>
                {
                    var item = items[i];
                    await WaitAsync(token).ConfigureAwait(false);
                    await item.Package.ExecuteItemAsync(item, this, i, token).ConfigureAwait(false);
                    Report(i, AssetTransferStage.Ready, item.Bundle.Length);
                }).ConfigureAwait(false);
        }
        finally
        {
            lock (sync)
            {
                running = false;
                observer = null;
                started = null;
            }
        }
    }
}

public sealed partial class AssetDelivery
{
    public Task<AssetDownloadPlan> PlanAsync(IEnumerable<string> requested, CancellationToken cancellation = default) =>
        PlanBundlesAsync(requested, initialSelection, cancellation);

    public Task<AssetDownloadPlan> PlanBundlesAsync(IEnumerable<string> requested, ResourceSelection? selection,
        CancellationToken cancellation = default) => InspectAsync(ResolveBundles(requested, selection), cancellation);

    public Task<AssetDownloadPlan> PlanResourcesAsync(IEnumerable<string> names, ResourceSelection selection,
        CancellationToken cancellation = default) => InspectAsync(Selected(names, selection), cancellation);

    public long? AvailableDiskBytes
    {
        get
        {
#if ILBACKPORT_WP7
            // The phone uses isolated storage. A drive's free space does not describe the app quota.
            return null;
#else
            if (cache == null) return null;
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(cache))!).AvailableFreeSpace; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return null; }
#endif
        }
    }

    private async Task<AssetDownloadPlan> InspectAsync(IEnumerable<(AssetDelivery Package, AssetBundleInfo Bundle)> closure,
        CancellationToken cancellation)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        cancellation.ThrowIfCancellationRequested();
        var items = new List<DeliveryItem>();
        foreach (var (package, bundle) in closure.DistinctBy(p => (p.Package, p.Bundle.Hash)))
        {
            BclCompat.ThrowIfDisposed(package.disposed, package);
            bool installed = false;
            if (!package.WorkerSafe)
            {
                package.CheckInstallThread();
                installed = package.HasInstalledBundle(bundle.Hash + ".bundle", bundle, cancellation);
            }
            var item = new DeliveryItem(package, bundle, installed);
            if (!package.WorkerSafe) Inspect(item, cancellation);
            items.Add(item);
        }
        var background = items.Where(i => i.Package.WorkerSafe).ToArray();
        if (background.Length > 0)
            await BclCompat.ForEachAsync(background, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellation },
                (item, token) => { Inspect(item, token); return default; }).ConfigureAwait(false);
        return new AssetDownloadPlan(items.ToArray());

        static void Inspect(DeliveryItem item, CancellationToken token)
        {
            var package = item.Package;
            string file = item.Bundle.Hash + ".bundle";
            string? path = package.cache == null ? null : Path.Combine(package.cache, file);
            item.Local = package.SelectLocal(file, path, item.Bundle, item.Installed, token);
            if (item.Local) return;
            var part = new FileInfo(path + ".part");
#if ILBACKPORT
            if (part.Exists && part.Length == item.Bundle.Length) item.Partial = part.Length;
#else
            if (part.Exists && part.Length <= item.Bundle.Length) item.Partial = part.Length;
#endif
        }
    }

    internal ValueTask ExecuteItemAsync(DeliveryItem item, AssetDownloadPlan plan, int index, CancellationToken cancellation)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        // Thread-affine installations were verified by the planner on the owning thread.
        if (!WorkerSafe && item.Local && http == null) return default;
        return EnsureAsync(item.Bundle, item.Installed, cancellation, plan, index);
    }
}
