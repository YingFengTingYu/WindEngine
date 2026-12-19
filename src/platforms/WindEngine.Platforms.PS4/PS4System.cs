using OpenOrbis;
using static OpenOrbis.OrbisSystemServiceParamId;

namespace WindEngine.Platforms.PS4;

internal static unsafe class PS4System
{
    internal static bool IsActive
    {
        get
        {
            int rc = SystemService.GetStatus(out var status);
            if (rc < 0) throw new InvalidOperationException($"sceSystemServiceGetStatus failed (0x{rc:x8}).");
            return status.is_system_ui_overlaid == 0 && status.is_in_background_execution == 0;
        }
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
