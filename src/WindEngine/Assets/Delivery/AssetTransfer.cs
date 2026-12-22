using System.Net;
using System.Net.Http.Headers;
using WindEngine.Assets.Catalog;

namespace WindEngine.Assets.Delivery;

public sealed partial class AssetDelivery
{
    private static readonly AssetDownloadOptions defaults = new();

    private async Task DownloadAsync(AssetBundleInfo bundle, string path, AssetDownloadPlan? plan, int index, CancellationToken token)
    {
        string part = path + ".part";
        var options = plan?.Options ?? defaults;
        var uri = new Uri(remote!, bundle.Hash + ".bundle");
        int retries = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (plan != null) await plan.WaitAsync(token).ConfigureAwait(false);
            try
            {
                using (var output = new FileStream(part, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 65536, true))
                {
                    if (output.Length > bundle.Length) output.SetLength(0);
                    long start = output.Length;
                    if (start < bundle.Length)
                    {
                        if (options.AllowNetwork?.Invoke() == false)
                            throw new InvalidOperationException("Network access prohibited for this download plan.");
#if ILBACKPORT
                        // Legacy HttpClient supports only full GET. Never append an unverified range.
                        using var response = await http!.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                        if (response.StatusCode == HttpStatusCode.OK)
#else
                        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("identity"));
                        if (start > 0) request.Headers.Range = new RangeHeaderValue(start, null);
                        using var response = await http!.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                        if (response.StatusCode == HttpStatusCode.PartialContent)
                        {
                            var range = response.Content.Headers.ContentRange;
                            if (range?.Unit != "bytes" || range.From != start || range.To != bundle.Length - 1 || range.Length != bundle.Length)
                            {
                                if (start == 0) throw new InvalidDataException("Inconsistent bundle content range.");
                                output.SetLength(0);
                                continue;
                            }
                        }
                        else if (response.StatusCode == HttpStatusCode.OK)
#endif
                        {
                            output.SetLength(0);
                            start = 0;
                        }
                        else if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && start > 0)
                        {
                            output.SetLength(0);
                            continue;
                        }
                        else if ((int)response.StatusCode >= 500 || (int)response.StatusCode is 408 or 429)
                            throw new HttpRequestException($"Transient asset response {(int)response.StatusCode}.");
                        else throw new InvalidDataException($"Unexpected response {(int)response.StatusCode} for {bundle.Name}.");

                        output.Position = start;
                        plan?.Report(index, AssetTransferStage.Downloading, start);
                        using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                        byte[] buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(65536);
                        try
                        {
                            while (true)
                            {
                                if (plan != null) await plan.WaitAsync(token).ConfigureAwait(false);
                                int size = await source.ReadAsync(buffer.AsMemory(0, 65536), token).ConfigureAwait(false);
                                if (size == 0) break;
                                if (size > bundle.Length - output.Position)
                                {
                                    output.SetLength(0);
                                    throw new InvalidDataException("Bundle exceeds its catalog length.");
                                }
                                await output.WriteAsync(buffer.AsMemory(0, size), token).ConfigureAwait(false);
                                plan?.Report(index, AssetTransferStage.Downloading, output.Position, size);
                            }
                        }
                        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
                        if (output.Length != bundle.Length) throw new EndOfStreamException("Incomplete bundle.");
                    }

                    plan?.Report(index, AssetTransferStage.Verifying, output.Length);
                    output.Position = 0;
                    if (!MatchesBundle(output, bundle, token))
                    {
                        output.SetLength(0);
                        if (start > 0) continue; // A damaged prefix gets one fresh request.
                        throw new InvalidDataException("Downloaded bundle checksum failed.");
                    }
                    output.Flush(true);
                }
                token.ThrowIfCancellationRequested();
                BclCompat.MoveFile(part, path, true);
                return;
            }
            catch (Exception e) when (!token.IsCancellationRequested && retries < options.MaxRetries &&
                e is HttpRequestException or EndOfStreamException or OperationCanceledException or IOException)
            {
                var info = new FileInfo(part);
                plan?.Report(index, AssetTransferStage.Retrying, info.Exists ? Math.Min(info.Length, bundle.Length) : 0);
                double delay = options.RetryDelay.TotalMilliseconds * (1 << Math.Min(retries++, 10));
#if ILBACKPORT
                var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var timer = new Timer(_ => ready.TrySetResult(true), null, (int)Math.Min(delay, 30000), Timeout.Infinite);
                await ready.Task.WaitAsync(token).ConfigureAwait(false);
#else
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(delay, 30000)), token).ConfigureAwait(false);
#endif
            }
        }
    }

    /// <summary>Remove only inactive WindEngine partial downloads. Complete cache entries and installations are untouched.</summary>
    public static long TrimPartialDownloads(string directory, long maxBytes = 512L << 20, TimeSpan? maxAge = null)
    {
        if (maxBytes < 0 || maxAge < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        if (!Directory.Exists(directory)) return 0;
        long kept = 0, removed = 0;
        var now = DateTime.UtcNow;
        var age = maxAge ?? TimeSpan.FromDays(7d);
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.bundle.part").OrderByDescending(f => f.LastWriteTimeUtc))
        {
            if (file.Name.Length != 64 + ".bundle.part".Length || !file.Name.Take(64).All(Uri.IsHexDigit)) continue;
            var gate = gates[(StringComparer.Ordinal.GetHashCode(file.Name.Substring(0, 64)) & int.MaxValue) % gates.Length];
#if ILBACKPORT
            lock (gate)
            {
                if (gate.CurrentCount == 0) continue;
                gate.WaitAsync().GetAwaiter().GetResult();
            }
#else
            if (!gate.Wait(0)) continue;
#endif
            try
            {
                if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                long length = file.Length;
                if (now - file.LastWriteTimeUtc <= age && length <= maxBytes - kept) kept += length;
                else { file.Delete(); removed += length; }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            finally { gate.Release(); }
        }
        return removed;
    }
}
