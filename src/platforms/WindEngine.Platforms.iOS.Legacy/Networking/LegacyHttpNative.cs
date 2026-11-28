using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Platforms.iOS.Legacy;

internal static unsafe class LegacyHttpNative
{
    private static readonly Lazy<bool> trust = new(() =>
    {
        string bundle = Marshal.PtrToStringUTF8(NativeMethods.WindLegacy_Bundle()) ?? AppContext.BaseDirectory;
        byte[] error = new byte[512];
        if (WindLegacyTrust_Initialize(Path.Combine(bundle, "wind-https-trust"), error, error.Length) == 0)
        {
            int length = Array.IndexOf(error, (byte)0);
            throw new IOException(Encoding.UTF8.GetString(error, 0, length < 0 ? error.Length : length));
        }
        return true;
    });

    internal static void InitializeTrust() => _ = trust.Value;

    [DllImport("__Internal")]
    private static extern int WindLegacyTrust_Initialize([MarshalAs(UnmanagedType.LPUTF8Str)] string directory, [Out] byte[] error, int capacity);

    [DllImport("__Internal")]
    internal static extern void WindLegacyHttp_Start(int request,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string url, [MarshalAs(UnmanagedType.LPUTF8Str)] string method,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string headers, nint body, int length, int allowRedirect,
        delegate* unmanaged[Cdecl]<int, int, nint, int, nint, nint, int, void> callback);

    [DllImport("__Internal")]
    internal static extern void WindLegacyHttp_Cancel(int request);
}
