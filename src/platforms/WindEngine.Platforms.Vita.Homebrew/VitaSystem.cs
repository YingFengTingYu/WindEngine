using System.Text;
using WindEngine.App.Services;
using WindEngine.Input;

namespace WindEngine.Platforms.Vita.Homebrew;

public readonly record struct VitaBatteryState(int? Percent, bool? Charging, bool? ExternalPower);

internal static unsafe class VitaSystem
{
    internal static VitaBatteryState Battery()
    {
        static bool? Flag(int value) => value switch { 0 => false, 1 => true, _ => null };
        int percent = scePowerGetBatteryLifePercent();
        return new(percent is >= 0 and <= 100 ? percent : null,
            Flag(scePowerIsBatteryCharging()), Flag(scePowerIsPowerOnline()));
    }

    internal static string ReceiveLiveArea()
    {
        SceAppUtilAppEventParam ev = default;
        if (sceAppUtilReceiveAppEvent(&ev) < 0 || ev.type == 0) return null;
        // The SDK parser validates the event. Bound the result even on missing termination.
        Span<byte> data = stackalloc byte[1024];
        data.Clear();
        fixed (byte* buffer = data)
            if (sceAppUtilAppEventParseLiveArea(&ev, buffer) < 0) return null;
        int length = data.IndexOf((byte)0);
        return length > 0 ? Encoding.UTF8.GetString(data[..length]) : null;
    }

    private const SceSysmoduleModuleId NotificationModule = SceSysmoduleModuleId.SCE_SYSMODULE_NOTIFICATION_UTIL;
    internal static SystemNotifications OpenNotifications(out bool ownsModule)
    {
        ownsModule = false;
        if (sceSysmoduleIsLoaded(NotificationModule) != 0)
        {
            int result = sceSysmoduleLoadModule(NotificationModule);
            if (result < 0)
            {
                Console.Error.WriteLine($"Notification module unavailable (0x{result:x8})");
                return null;
            }
            ownsModule = true;
        }
        return RunningNotifications.Create(Send);
    }

    internal static void UnloadNotifications() => sceSysmoduleUnloadModule(NotificationModule);

    // sceNotificationUtilSendNotification requires a 0x410-byte UTF-16 buffer.
    internal const int NotificationCapacity = 0x410 / sizeof(char);
    internal static void FormatNotification(LocalNotification item, Span<char> buffer)
    {
        buffer.Clear();
        string message = $"{item.Title}\n{item.Body}".Replace('\0', ' ');
        TextInputState.TruncateUtf16(message, buffer.Length - 1).AsSpan().CopyTo(buffer);
    }

    private static bool Send(LocalNotification item)
    {
        Span<char> buffer = stackalloc char[NotificationCapacity];
        FormatNotification(item, buffer);
        fixed (char* text = buffer)
        {
            int result = sceNotificationUtilSendNotification((ushort*)text);
            if (result < 0) Console.Error.WriteLine($"Notification failed (0x{result:x8})");
            return result >= 0;
        }
    }
}
