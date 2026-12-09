using System.Security.Cryptography;
using System.Text;

namespace WindEngine.Platforms.Windows;

internal static class NotificationProfile
{
    internal static string Scope(string directory, bool ignoreCase = false)
    {
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (ignoreCase) path = path.ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)).AsSpan(0, 16));
    }
}
