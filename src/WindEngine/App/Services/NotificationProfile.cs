using System.Security.Cryptography;
using System.Text;

namespace WindEngine.App.Services;

internal static class NotificationProfile
{
    internal static string Scope(string directory, bool ignoreCase = false)
    {
        string path = BclCompat.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (ignoreCase) path = path.ToUpperInvariant();
        return BclCompat.ToHexString(BclCompat.HashData(Encoding.UTF8.GetBytes(path)).AsSpan(0, 16));
    }
}
