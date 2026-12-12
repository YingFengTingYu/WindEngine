using WindEngine.Graphics.Drawing;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Windows;

internal static unsafe class Win32WindowAppearance
{
    private enum Attribute
    {
        LegacyDarkMode = 19, DarkMode = 20, Corners = 33, BorderColor = 34,
        CaptionColor = 35, TextColor = 36, SystemBackdrop = 38
    }

    private static readonly delegate* unmanaged[Stdcall]<nint, Attribute, int*, uint, int> setAttribute;

    // Resolve on first use after the version check. An XP-targeted executable must
    // be loadable even when dwmapi.dll is absent from the system.
    static Win32WindowAppearance()
    {
        if (NativeLibrary.TryLoad("dwmapi.dll", typeof(Win32WindowAppearance).Assembly,
            DllImportSearchPath.System32, out nint module))
        {
            if (NativeLibrary.TryGetExport(module, "DwmSetWindowAttribute", out nint address))
                setAttribute = (delegate* unmanaged[Stdcall]<nint, Attribute, int*, uint, int>)address;
            else
                NativeLibrary.Free(module);
        }
    }

    internal static bool Apply(nint window, WindowsWindowAppearance appearance)
    {
        if (setAttribute == null)
            return false;

        bool highContrast = Win32Native.IsHighContrast();
        bool dark = !highContrast && (appearance.Theme == WindowsTitleBarTheme.Dark ||
            (appearance.Theme == WindowsTitleBarTheme.System && Win32Native.IsDarkAppTheme()));
        int result = Set(window, Attribute.DarkMode, dark ? 1 : 0);
        if (result == unchecked((int)0x80070057) && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            result = Set(window, Attribute.LegacyDarkMode, dark ? 1 : 0);

        bool applied = result >= 0;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            return applied && appearance.Corners == WindowsWindowCorners.System && appearance.Backdrop == WindowsWindowBackdrop.System &&
                appearance.BorderColor == null && appearance.CaptionColor == null && appearance.TextColor == null;

        applied &= Set(window, Attribute.Corners, (int)appearance.Corners) >= 0;
        applied &= Set(window, Attribute.BorderColor, ColorRef(highContrast ? null : appearance.BorderColor)) >= 0;
        applied &= Set(window, Attribute.CaptionColor, ColorRef(highContrast ? null : appearance.CaptionColor)) >= 0;
        applied &= Set(window, Attribute.TextColor, ColorRef(highContrast ? null : appearance.TextColor)) >= 0;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
            applied &= Set(window, Attribute.SystemBackdrop, (int)(highContrast ? WindowsWindowBackdrop.None : appearance.Backdrop)) >= 0;
        else
            applied &= appearance.Backdrop == WindowsWindowBackdrop.System;
        return applied;
    }

    private static int Set(nint window, Attribute attribute, int value) =>
        setAttribute(window, attribute, &value, sizeof(int));

    private static int ColorRef(Color? color)
    {
        if (color is not Color rgb)
            return -1; // DWMWA_COLOR_DEFAULT
        return Math.Clamp(rgb.Red, 0, 255) | (Math.Clamp(rgb.Green, 0, 255) << 8) | (Math.Clamp(rgb.Blue, 0, 255) << 16);
    }
}
