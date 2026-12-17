using System.Text;
using static Libnx.Nx;
using NX = Libnx;

namespace WindEngine.Platforms.Switch.Homebrew;

internal static unsafe partial class SwitchNative
{
    internal static string GetSystemLanguage()
    {
        if (setInitialize() != 0) return string.Empty;
        try
        {
            ulong language;
            if (setGetSystemLanguage(&language) != 0) return string.Empty;
            return Encoding.UTF8.GetString(new ReadOnlySpan<byte>(&language, sizeof(ulong)).TrimEnd((byte)0));
        }
        finally { setExit(); }
    }

    internal static string ShowKeyboard(string initialText, int maxLength, bool multiline, bool secure)
    {
        ResetInput();
        NX.SwkbdConfig config;
        if (swkbdCreate(&config, 0) != 0) return null;
        try
        {
            swkbdConfigMakePresetDefault(&config);
            swkbdConfigSetType(&config, NX.SwkbdType.SwkbdType_All);
            swkbdConfigSetReturnButtonFlag(&config, (ushort)(multiline ? 1 : 0));
            swkbdConfigSetPasswordFlag(&config, secure ? 1u : 0u);
            fixed (byte* text = Encoding.UTF8.GetBytes((initialText ?? "") + '\0'))
                swkbdConfigSetInitialText(&config, text);
            swkbdConfigSetStringLenMax(&config, (uint)maxLength);
            swkbdConfigSetStringLenMin(&config, 0);
            byte[] bytes = new byte[0x1000];
            fixed (byte* output = bytes)
                if (swkbdShow(&config, output, (nuint)bytes.Length) != 0) return null;
            int end = Array.IndexOf(bytes, (byte)0);
            return end >= 0 ? Encoding.UTF8.GetString(bytes, 0, end) : null;
        }
        finally
        {
            swkbdClose(&config);
            ResetInput();
        }
    }

    // The News applet allows public URLs without title-specific web content.
    internal static uint OpenUrl(string url)
    {
        NX.WebCommonConfig config;
        NX.WebCommonReply reply;
        uint result;
        fixed (byte* address = Encoding.UTF8.GetBytes(url + '\0'))
            result = webNewsCreate(&config, address);
        if (result == 0) result = webConfigSetEcClientCert(&config, 0);
        if (hosversionAtLeast(2, 0, 0) != 0)
        {
            if (result == 0) result = webConfigSetShopJump(&config, 0);
            if (result == 0) result = webConfigSetBootAsMediaPlayer(&config, 0);
        }
        fixed (byte* filter = "^https?://.*"u8)
            if (result == 0) result = webConfigSetWhitelist(&config, filter);
        if (result == 0) result = webConfigShow(&config, &reply);
        if (result != 0) return result;
        NX.WebExitReason reason;
        result = webReplyGetExitReason(&reply, &reason);
        return result == 0 && (uint)reason > 3 ? MAKERESULT(Module_Libnx, LibnxError_BadInput) : result;
    }

    internal static uint ShowError(string title, string details)
    {
        fixed (byte* message = Encoding.UTF8.GetBytes(title + '\0'))
        fixed (byte* description = Encoding.UTF8.GetBytes(details + '\0'))
        {
            // ErrorType_Application is unsafe in hbmenu applet mode on 10.0.0+.
            if ((int)appletGetAppletType() is AppletType_Application or AppletType_SystemApplication)
            {
                NX.ErrorApplicationConfig app;
                uint result = errorApplicationCreate(&app, message, description);
                return result == 0 ? errorApplicationShow(&app) : result;
            }
            NX.ErrorSystemConfig system;
            uint status = errorSystemCreate(&system, message, description);
            return status == 0 ? errorSystemShow(&system) : status;
        }
    }
}
