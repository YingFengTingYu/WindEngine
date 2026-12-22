using OpenOrbis;
using static OpenOrbis.OrbisSystemServiceParamId;
using WindEngine.UI.Geometry;
using Events = OpenOrbis.ShadPS4.SystemService;

namespace WindEngine.Platforms.PS4.Homebrew;

/// <summary>The event body is only valid during the callback. Layout depends on the native event type.</summary>
public delegate void PS4SystemEventHandler(int eventType, ReadOnlySpan<byte> parameters);

internal static unsafe class PS4System
{
    internal const int OnResume = 0x10000000, DisplaySafeAreaUpdate = 0x10000005;
    private const int NoEvent = unchecked((int)0x80a10004);

    internal static bool Poll(out int events)
    {
        int rc = SystemService.GetStatus(out var status);
        if (rc < 0) throw new InvalidOperationException($"sceSystemServiceGetStatus failed (0x{rc:x8}).");
        events = status.event_num;
        return status.is_system_ui_overlaid == 0 && status.is_in_background_execution == 0;
    }

    internal static bool TryReceive(PS4SystemEventHandler handler)
    {
        Events.OrbisSystemServiceEvent value = default;
        int rc = Events.sceSystemServiceReceiveEvent(&value);
        if (rc == NoEvent) return false;
        if (rc < 0) throw new IOException($"sceSystemServiceReceiveEvent failed (0x{rc:x8}).");
        handler(value.eventType, new ReadOnlySpan<byte>(value.param, 8192));
        return true;
    }

    internal static UiThickness SafeArea(int width, int height)
    {
        Events.OrbisSystemServiceDisplaySafeAreaInfo info = default;
        int rc = Events.sceSystemServiceGetDisplaySafeAreaInfo(&info);
        if (rc < 0) throw new IOException($"sceSystemServiceGetDisplaySafeAreaInfo failed (0x{rc:x8}).");
        return Insets(width, height, info.ratio);
    }

    internal static UiThickness Insets(int width, int height, float ratio)
    {
        if (!(ratio > 0 && ratio <= 1)) throw new InvalidDataException("Invalid PS4 safe-area ratio.");
        float margin = (1 - ratio) * .5f;
        return new(MathF.Round(width * margin), MathF.Round(height * margin));
    }

    internal static bool CircleConfirms
    {
        get
        {
            int button;
            return SystemService.sceSystemServiceParamGetInt(
                (int)ORBIS_SYSTEM_SERVICE_PARAM_ID_ENTER_BUTTON_ASSIGN, &button) == 0 &&
                button == (int)OrbisSystemParamEnterButtonAssign.ORBIS_SYSTEM_PARAM_ENTER_BUTTON_ASSIGN_CIRCLE;
        }
    }

    internal static string Language()
    {
        int language;
        if (SystemService.sceSystemServiceParamGetInt((int)ORBIS_SYSTEM_SERVICE_PARAM_ID_LANG, &language) != 0) return "en-US";
        return language switch
        {
            0 => "ja", 1 => "en-US", 2 => "fr", 3 => "es", 4 => "de", 5 => "it", 6 => "nl",
            7 => "pt-PT", 8 => "ru", 9 => "ko", 10 => "zh-Hant", 11 => "zh-Hans", 12 => "fi",
            13 => "sv", 14 => "da", 15 => "nb", 16 => "pl", 17 => "pt-BR", 18 => "en-GB",
            19 => "tr", 20 => "es-419", 21 => "ar", 22 => "fr-CA", 23 => "cs", 24 => "hu",
            25 => "el", 26 => "ro", 27 => "th", 28 => "vi", 29 => "id", _ => "en-US"
        };
    }
}
