using WindEngine.Graphics.Drawing;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.Platforms.Windows;

internal static unsafe class AppearanceSmoke
{
    public static void Check(WindowsHost host)
    {
        var custom = new WindowsWindowAppearance
        {
            Theme = WindowsTitleBarTheme.Dark, Corners = WindowsWindowCorners.Square,
            Backdrop = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) ? WindowsWindowBackdrop.Acrylic : WindowsWindowBackdrop.System,
            CaptionColor = new Color(12, 34, 56),
            BorderColor = new Color(1, 2, 3), TextColor = Color.White
        };
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            host.SetWindowAppearance(custom);
            host.SetWindowAppearance(new());
            return;
        }

        nint module = NativeLibrary.Load("dwmapi.dll", typeof(AppearanceSmoke).Assembly, DllImportSearchPath.System32);
        try
        {
            var getAttribute = (delegate* unmanaged[Stdcall]<nint, int, int*, uint, int>)NativeLibrary.GetExport(module, "DwmGetWindowAttribute");
            HighContrast contrast = new() { Size = (uint)sizeof(HighContrast) };
            if (!SystemParametersInfoW(0x0042, contrast.Size, ref contrast, 0))
                throw new InvalidOperationException("Cannot query high contrast.");
            bool highContrast = (contrast.Flags & 1) != 0;
            CheckValue(33, 2); // Startup corner preference survives fullscreen.
            if (!host.SetWindowAppearance(custom))
                throw new InvalidOperationException("DWM rejected a window appearance attribute.");
            CheckValue(20, highContrast ? 0 : 1);
            CheckValue(33, 1);
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
                CheckValue(38, highContrast ? 1 : 3);
            if (!host.SetWindowAppearance(new()))
                throw new InvalidOperationException("DWM rejected a window appearance reset.");
            CheckValue(33, 0);
            Console.WriteLine("DWM startup, runtime overrides and reset passed.");

            void CheckValue(int attribute, int expected)
            {
                int actual = 0;
                Marshal.ThrowExceptionForHR(getAttribute(host.WindowHandle, attribute, &actual, sizeof(int)));
                if (actual != expected)
                    throw new InvalidOperationException($"DWM attribute {attribute}: got {actual:X}, expected {expected:X}");
            }
        }
        finally
        {
            NativeLibrary.Free(module);
        }
    }

    private struct HighContrast { public uint Size, Flags; public nint DefaultScheme; }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SystemParametersInfoW(uint action, uint size, ref HighContrast value, uint flags);
}
