using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.Platforms.SDL;

unsafe
{
    // Sizes and offsets from the SDL 2.32.10 headers.
    Equal(56, sizeof(SdlEvent), nameof(SdlEvent));
    Equal(72, sizeof(SdlSysWmInfo), nameof(SdlSysWmInfo));
    Equal(8, Marshal.OffsetOf<SdlSysWmInfo>(nameof(SdlSysWmInfo.Info)).ToInt32(), "SDL_SysWMinfo.info");
    Equal(16 + 2 * IntPtr.Size, sizeof(SdlAudioSpec), nameof(SdlAudioSpec));
    Equal(16, Marshal.OffsetOf<SdlAudioSpec>(nameof(SdlAudioSpec.Callback)).ToInt32(), "SDL_AudioSpec.callback");
    Equal(16 + IntPtr.Size, Marshal.OffsetOf<SdlAudioSpec>(nameof(SdlAudioSpec.UserData)).ToInt32(), "SDL_AudioSpec.userdata");
    Equal(36, sizeof(SdlSensorEventData), nameof(SdlSensorEventData));
    Equal(44, sizeof(SdlSensorEventPacked4), nameof(SdlSensorEventPacked4));
    Equal(36, Marshal.OffsetOf<SdlSensorEventPacked4>(nameof(SdlSensorEventPacked4.TimestampUs)).ToInt32(), "packed SDL_SensorEvent.timestamp_us");

    // WindEngine's 32-bit desktop target is Windows. Its SDL build packs this field to four bytes.
    if (OperatingSystem.IsWindows() || IntPtr.Size == 8)
    {
        const ulong timestamp = 0x0123456789abcdef;
        int timestampOffset = IntPtr.Size == 4 ? 36 : 40;
        SdlEvent sensorEvent = default;
        Unsafe.WriteUnaligned((byte*)&sensorEvent + timestampOffset, timestamp);
        Equal(timestamp, sensorEvent.SensorTimestampUs, "SDL_SensorEvent timestamp");
    }
}

Console.WriteLine($"PASS SDL2 ABI layouts ({RuntimeInformation.ProcessArchitecture})");

// A persisted toast URI identifies the Windows save directory regardless of path casing.
var profile = Path.Combine(Path.GetTempPath(), "wind-profile");
string scope = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
    System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(profile).ToUpperInvariant())).AsSpan(0, 16));
const string payload = "菜地/1 2";
string uri = "wind-notify-" + scope + "://open/" + Uri.EscapeDataString(payload);
if (!Win32Notifications.TryDecodeActivation(profile.ToUpperInvariant() + Path.DirectorySeparatorChar, uri, out var value) || value != payload ||
    Win32Notifications.TryDecodeActivation(profile + "2", uri, out _))
    throw new InvalidOperationException("Wrong Win32 toast profile activation.");
if (OperatingSystem.IsWindows() && (!SdlNotifications.TryDecodeActivation(profile, uri, out value) || value != payload))
    throw new InvalidOperationException("SDL did not decode a Windows toast launch URI.");
Console.WriteLine("PASS Win32 toast activation profile");

static void Equal<T>(T expected, T actual, string name) where T : IEquatable<T>
{
    if (!actual.Equals(expected))
    {
        throw new InvalidOperationException($"{name}: expected {expected}, got {actual}.");
    }
}
