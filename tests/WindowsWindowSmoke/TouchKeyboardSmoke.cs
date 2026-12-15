using WindEngine.Platforms.Windows;

internal static class TouchKeyboardSmoke
{
    internal static void CheckGeometry()
    {
        // The keyboard is on the monitor to the left of the primary display.
        Win32Native.RECT pane = new() { left = -1920, top = 720, right = 0, bottom = 1080 };
        Check(pane, -1920, 0, 1920, 1080, 360);
        Check(pane, -1200, 300, 800, 600, 180);
        Check(pane, -1200, 120, 800, 600, 0);
        Check(pane, -1200, 740, 800, 240, 240);
        Check(pane, 0, 300, 800, 600, 0);
        Check(pane, -1200, 1080, 800, 600, 0);
        Check(default, -100, -100, 800, 600, 0);
        Console.WriteLine("PASS touch keyboard coverage across windows and monitors");

        static void Check(Win32Native.RECT pane, int x, int y, int width, int height, int expected)
        {
            int actual = Win32TouchKeyboard.OccludedHeight(pane, x, y, width, height);
            if (actual != expected) throw new InvalidOperationException($"Expected {expected} occluded pixels, got {actual}.");
        }
    }

    internal static void Check()
    {
        CheckGeometry();
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 2)) return;
        var keyboard = new Win32TouchKeyboard();
        for (int i = 0; i < 2; i++)
        {
            keyboard.TrackLocation(true);
            try
            {
                if (!SpinWait.SpinUntil(() => keyboard.ScreenBounds.HasValue, TimeSpan.FromSeconds(3)))
                    throw new InvalidOperationException("No response from the Windows input pane.");
            }
            finally { keyboard.TrackLocation(false); }
            if (keyboard.ScreenBounds.HasValue) throw new InvalidOperationException("Stale keyboard bounds after focus loss.");
        }
        Console.WriteLine("PASS Windows input pane tracking and reset");
    }
}
