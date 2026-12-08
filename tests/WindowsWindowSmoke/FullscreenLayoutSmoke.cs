using WindEngine.Platforms.Windows;

internal static class FullscreenLayoutSmoke
{
    public static void Check()
    {
        var primary = CreateMonitor("Primary", 0, 0, 3840, 2160, 60, primary: true);
        var other = CreateMonitor("Left", -2560, -360, 2560, 1440, 144);
        var below = CreateMonitor("Below", -1920, 1080, 1920, 1080, 144);
        List<Win32FullscreenLayout.Monitor> monitors = [primary, below, other];
        var current = Win32FullscreenLayout.Select(monitors, other.Info, null, composited: true);
        Require(current.DisplayName == "Left" && current.Bounds.Equals(other.Bounds));
        // Both edges are adjacent. Keep the extra pixels away from the neighbor with a different refresh rate.
        Require(current.ExtraWidth == 0 && current.ExtraHeight == 2);
        var explicitDisplay = Win32FullscreenLayout.Select(monitors, other.Info, "primary", composited: false);
        Require(explicitDisplay.Bounds.Equals(primary.Bounds) && explicitDisplay.ExtraWidth == 0 && explicitDisplay.ExtraHeight == 0);
        var afterDisconnect = Win32FullscreenLayout.Select([primary, below], below.Info, current.DisplayName, composited: true);
        Require(afterDisconnect.DisplayName == "Below" && afterDisconnect.Bounds.Equals(below.Bounds));

        int width = Win32Native.ScaleForDpi(320, 144), height = Win32Native.ScaleForDpi(240, 144);
        var restored = WindowsHost.FitWindowToWorkArea(primary.Bounds, width, height, other.Info.rcWork);
        Require(restored.Width == 480 && restored.Height == 360 &&
            restored.right == other.Info.rcWork.right && restored.bottom <= other.Info.rcWork.bottom);
        Console.WriteLine("Simulated monitor layout, disconnect fallback and 150% DPI restore bounds passed.");
    }

    private static Win32FullscreenLayout.Monitor CreateMonitor(string name, int x, int y, int width, int height,
        int refresh, bool primary = false)
    {
        Win32Native.RECT bounds = new() { left = x, top = y, right = x + width, bottom = y + height };
        var work = bounds;
        work.bottom -= 48;
        return new((nint)(x + y + 1), new()
        {
            szDevice = name,
            rcMonitor = bounds,
            rcWork = work,
            dwFlags = primary ? 1u : 0u
        }, refresh);
    }

    private static void Require(bool value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string expression = "")
    {
        if (!value) throw new InvalidOperationException(expression);
    }
}
