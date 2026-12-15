using System.Text;

namespace WindEngine.Platforms.Tizen;

/// <summary>App-private, one-use activation payloads that survive process termination.</summary>
internal sealed class NotificationLaunchStore(string dataRoot)
{
    private const int MaxRecords = 64;
    private const int MaxPayloadBytes = 16 * 1024;
    private static readonly TimeSpan Retention = TimeSpan.FromDays(7);
    private readonly string folder = Path.Combine(dataRoot, "windengine-notification-activation");
    private readonly object gate = new();

    internal static bool IsToken(string token) => Guid.TryParseExact(token, "N", out _);

    internal bool TryRecord(string payload, out string token)
    {
        token = null;
        if (Encoding.UTF8.GetByteCount(payload) > MaxPayloadBytes) return false;
        lock (gate)
        {
            string key = Guid.NewGuid().ToString("N");
            string partial = Path.Combine(folder, key + ".new");
            try
            {
                Directory.CreateDirectory(folder);
                var cutoff = DateTime.UtcNow - Retention;
                var entries = new DirectoryInfo(folder).GetFiles("*.payload")
                    .OrderByDescending(item => item.LastWriteTimeUtc).ToArray();
                for (int i = 0; i < entries.Length; i++)
                    if (i >= MaxRecords - 1 || entries[i].LastWriteTimeUtc < cutoff) entries[i].Delete();
                foreach (var entry in new DirectoryInfo(folder).GetFiles("*.new"))
                    if (entry.LastWriteTimeUtc < cutoff) entry.Delete();
                File.WriteAllText(partial, payload, Encoding.UTF8);
                File.Move(partial, PayloadPath(key));
                token = key;
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                TryDelete(partial);
                return false;
            }
        }
    }

    internal bool TryTake(string token, out string payload)
    {
        payload = null;
        if (!IsToken(token)) return false;
        lock (gate)
        {
            string path = PayloadPath(token);
            string claimed = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".new");
            try { File.Move(path, claimed); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
            try
            {
                var file = new FileInfo(claimed);
                if (file.LastWriteTimeUtc < DateTime.UtcNow - Retention || file.Length > MaxPayloadBytes + 3) return false;
                payload = File.ReadAllText(claimed, Encoding.UTF8);
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
            finally { TryDelete(claimed); }
        }
    }

    internal void Forget(string token)
    {
        if (IsToken(token)) TryDelete(PayloadPath(token));
    }

    private string PayloadPath(string token) => Path.Combine(folder, token + ".payload");

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
