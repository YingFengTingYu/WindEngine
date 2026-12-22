using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using WindEngine.Assets;
using WindEngine.Assets.Delivery;
using WindEngine.Assets.Storage;
using WindEngine.Build;
using WindEngine.Resources;
using WindEngine.App;
using WindEngine.Resources.Loaders;

internal static class DownloadPlanTests
{
    private sealed class Server(string root) : HttpMessageHandler
    {
        public readonly List<long> Starts = [];
        public bool Ignore, WrongRange, Busy;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            long offset = request.Headers.Range?.Ranges.Single().From ?? 0;
            Starts.Add(offset);
            if (Busy)
            {
                Busy = false;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }
            var bytes = File.ReadAllBytes(Path.Combine(root, Path.GetFileName(request.RequestUri.AbsolutePath)));
            if (Ignore) offset = 0;
            var content = new ByteArrayContent(bytes[(int)offset..]);
            if (offset > 0)
                content.Headers.ContentRange = new ContentRangeHeaderValue(WrongRange ? 0 : offset, bytes.Length - 1, bytes.Length);
            return Task.FromResult(new HttpResponseMessage(offset == 0 ? HttpStatusCode.OK : HttpStatusCode.PartialContent) { Content = content });
        }
    }

    private sealed class Observer(Action<AssetDownloadProgress> report) : IProgress<AssetDownloadProgress>
    {
        public void Report(AssetDownloadProgress value) => report(value);
    }

    private sealed class ReadyObserver(Action<ResourceReadyProgress> report) : IProgress<ResourceReadyProgress>
    {
        public void Report(ResourceReadyProgress value) => report(value);
    }

    private static void Load(AssetDelivery delivery, AssetDownloadPlan plan, byte[] bytes, long expectedTraffic)
    {
        using var loop = new AppLoop();
        using var scope = loop.Enter();
        using var manager = new ResourceManager { BackgroundPreparation = true };
        manager.Register(new BinaryResourceLoader());
        manager.Mount(new AssetPackage("sample", "sample.catalog", delivery));
        var art = manager.Get<BinaryResource>(new("sample", "Art"));
        var history = new List<ResourceReadyProgress>();
        ResourceLease<BinaryResource> Run(Action<ResourceReadyProgress> report, CancellationToken token = default)
        {
            var task = plan.LoadAsync(art, new ReadyObserver(report), token);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!task.IsCompleted)
            {
                if (watch.Elapsed.TotalSeconds > 10) throw new TimeoutException();
                loop.Pump();
                Thread.Yield();
            }
            return task.GetAwaiter().GetResult();
        }
        using (var lease = Run(history.Add))
        {
            if (!lease.Value.Bytes.Span.SequenceEqual(bytes) || history[^1].Download.NetworkBytes != expectedTraffic ||
                history[^1] is not { Stage: ResourceReadyStage.Ready, Fraction: 1, LoadedCount: 2, TotalCount: 2 } ||
                history.Take(history.Count - 1).Any(p => p.Fraction >= 1) ||
                !history.Any(p => p.Stage == ResourceReadyStage.Delivery && p.Download.NetworkBytes > 0) ||
                !history.Any(p => p.Stage == ResourceReadyStage.Finalizing && p.LoadedCount == 1))
                throw new Exception("Delivery completed before resource publication.");
        }
        using var cancel = new CancellationTokenSource();
        try
        {
            using var unused = Run(p => { if (p.LoadedCount == 1) cancel.Cancel(); }, cancel.Token);
            throw new Exception("Cancelled local load completed.");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        try
        {
            using var unused = Run(p => { if (p.Stage == ResourceReadyStage.Ready) throw new InvalidOperationException("observer"); });
            throw new Exception("Observer failure lost.");
        }
        catch (InvalidOperationException e) when (e.Message == "observer") { }
        if (manager.CaptureResidency("sample").Any(r => r.IsLoaded)) throw new Exception("Cancelled delivery leaked leases.");
    }

    public static async Task Run()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string cache = Path.Combine(root.FullName, "cache"), name = "sample.catalog";
            using var manifest = JsonDocument.Parse("""{"package":"sample","bundles":{"startup":["menu"],"rules":[{"match":".+","name":"$0"}]}}""");
            byte[] payload = new byte[400000];
            new Random(34).NextBytes(payload);
            using (var builder = new AssetBundleBuilder(manifest.RootElement))
            {
                builder.Add(new("Home", "menu", "wind.binary", 1, new byte[] { 1 }));
                builder.Add(new("Art", "chapter", "wind.binary", 1, payload, Dependencies: ["Home"]));
                builder.Write(Path.Combine(root.FullName, name));
            }
            using var local = new AssetPackage("sample", name, new LooseAssetStorage(root.FullName));
            var art = local.Catalog.Bundles.Single(b => b.Name == "chapter");
            string file = art.Hash + ".bundle", path = Path.Combine(cache, file), part = path + ".part";
            var install = new LooseAssetStorage(f => f == file ? throw new FileNotFoundException() :
                File.OpenRead(Path.Combine(root.FullName, f))) { WorkerSafe = true };
            var server = new Server(root.FullName);
            using var client = new HttpClient(server);
            Task<AssetDelivery> Open() => AssetDelivery.OpenAsync("sample", name, install, cache,
                AssetNetworkPolicy.OnDemand, client, new Uri("https://game.invalid/"));
            using (var first = await Open())
            {
                var plan = await first.PlanAsync(["chapter", "menu", "chapter"]);
                if (plan.BundleCount != 2 || plan.DownloadBytes != art.Length || plan.CachedBytes == 0 || server.Starts.Count != 0)
                    throw new Exception("Incorrect plan");
                try
                {
                    await plan.ExecuteAsync(options: new() { AllowNetwork = () => false });
                    throw new Exception("The plan bypassed the network policy.");
                }
                catch (InvalidOperationException) when (server.Starts.Count == 0) { }
                plan.Pause();
                using var cancel = new CancellationTokenSource();
                var task = plan.ExecuteAsync(new Observer(p =>
                {
                    if (p.NetworkBytes > 0) cancel.Cancel();
                }), cancel.Token);
                if (task.IsCompleted || server.Starts.Count != 0) throw new Exception("Paused plan transferred data.");
                plan.Resume();
                try { await task; throw new Exception("Missed cancellation."); }
                catch (OperationCanceledException) { }
                if (File.Exists(path) || !File.Exists(part)) throw new Exception("Partial data was published or lost.");
            }
            long offset = new FileInfo(part).Length;
            using var reopened = await Open();
            var resumed = await reopened.PlanResourcesAsync(["Art"], new ResourceSelection());
            if (offset <= 0 || offset >= art.Length || resumed.DownloadBytes != art.Length - offset || resumed.PartialBytes != offset)
                throw new Exception("Wrong remaining bytes.");
            Load(reopened, resumed, payload, art.Length - offset);
            if (!server.Starts.SequenceEqual([0L, offset]) || resumed.Progress.ReadyBundles != 2 ||
                resumed.Progress.Fraction != 1 || File.Exists(part))
                throw new Exception("Range was not resumed");
            var complete = await reopened.PlanAsync(["chapter"]);
            if (complete.DownloadBytes != 0) throw new Exception("Complete file missing from cache.");
            await complete.ExecuteAsync(options: new() { AllowNetwork = () => false });
            var full = File.ReadAllBytes(path);
            for (int i = 0; i < 4; i++)
            {
                File.Delete(path);
                var prefix = full[..200];
                if (i == 0) prefix[1] ^= 127;
                File.WriteAllBytes(part, prefix);
                server.Starts.Clear();
                server.Ignore = i == 1;
                server.WrongRange = i == 2;
                server.Busy = i == 3;
                var plan = await reopened.PlanAsync(["chapter"]);
                await plan.ExecuteAsync(options: new() { RetryDelay = TimeSpan.Zero });
                if (!File.ReadAllBytes(path).SequenceEqual(full) ||
                    !server.Starts.SequenceEqual(i switch { 1 => new long[] { 200 }, 3 => [200L, 200], _ => [200L, 0] }))
                    throw new Exception($"Recovery case {i}");
            }
            File.WriteAllBytes(part, full[..200]);
            string other = Path.Combine(cache, "notes.bundle.part");
            File.WriteAllText(other, "not a hash");
            if (AssetDelivery.TrimPartialDownloads(cache, 0) != 200 || !File.Exists(other) || !File.Exists(path))
                throw new Exception("Partial cleanup touched other files");
        }
        finally { root.Delete(true); }
    }
}
