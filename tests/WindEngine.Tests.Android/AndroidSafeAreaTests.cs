using System.Runtime.CompilerServices;
using WindEngine.Platforms.Android.Input;
using WindEngine.UI.Geometry;

internal static class AndroidSafeAreaTests
{
    public static void KeyboardCoverage()
    {
        Check(AndroidSafeArea.KeyboardOverlap(0, 800, 500) == 300);
        Check(AndroidSafeArea.KeyboardOverlap(60, 580, 500) == 140);
        Check(AndroidSafeArea.KeyboardOverlap(60, 440, 500) == 0);
        Check(AndroidSafeArea.KeyboardOverlap(200, 800, 952, 48) == 0);
        Check(AndroidSafeArea.KeyboardOverlap(200, 800, 700, 48) == 300);
    }

    private static readonly UiSize Phone = new(1080, 2400);

    // WindowInsets reports corners in current window order, starting at top left.
    internal static UiThickness PhoneInsets(int rotation, int width, int height, int tl, int tr, int br, int bl) =>
        AndroidSafeArea.IncludeRoundedCorners(default, new(0, 0, width, height), Phone, rotation,
            new(tl, tl, tl), new(width - tr, tr, tr), new(width - br, height - br, br), new(bl, height - bl, bl));

    public static void RoundedCorners()
    {
        Check(PhoneInsets(0, 1080, 2400, 72, 60, 35, 48) == new UiThickness(0, 72, 0, 48));
        Check(PhoneInsets(1, 2400, 1080, 60, 35, 48, 72) == new UiThickness(72, 0, 48, 0));
        Check(PhoneInsets(2, 1080, 2400, 35, 48, 72, 60) == new UiThickness(0, 48, 0, 72));
        Check(PhoneInsets(3, 2400, 1080, 48, 72, 60, 35) == new UiThickness(48, 0, 72, 0));

        // A split window can have the opposite aspect ratio to its display.
        UiRect wide = new(0, 0, 800, 400);
        var tl = new AndroidSafeArea.Corner(40, 40, 40);
        Check(AndroidSafeArea.IncludeRoundedCorners(default, wide, Phone, 0, tl, default, default, default)
            == new UiThickness(0, 40, 0, 0));
        UiSize tablet = new(2560, 1600);
        Check(AndroidSafeArea.IncludeRoundedCorners(default, wide, tablet, 0, tl, default, default, default)
            == new UiThickness(40, 0, 0, 0));
        Check(AndroidSafeArea.IncludeRoundedCorners(default, wide, tablet, 1, tl, default, default, default)
            == new UiThickness(0, 40, 0, 0));
    }

    public static void WindowInsets()
    {
        var bars = AndroidSafeArea.LegacyBars(new(0, 24, 0, 600), new(12, 24, 0, 48));
        Check(bars == new UiThickness(0, 24, 0, 48));
        var cutout = AndroidSafeArea.Union(bars, new(8, 32, 0, 0));
        Check(cutout == new UiThickness(8, 32, 0, 48));
        var system = AndroidSafeArea.Union(cutout, new(5, 0, 12, 4));
        Check(system == new UiThickness(8, 32, 12, 48));
        UiRect full = new(0, 0, 400, 800);
        Check(AndroidSafeArea.IncludeRoundedCorners(system, full, Phone, 0, default, default, default, default) == system);
        var tl = new AndroidSafeArea.Corner(40, 40, 40);
        Check(AndroidSafeArea.IncludeRoundedCorners(system, full, Phone, 0, tl, default, new(360, 760, 40), default) == system);

        // Leaving 8 pixels on the side intersects the radius-40 arc at 16.
        Check(AndroidSafeArea.IncludeRoundedCorners(new(8, 10, 0, 0), full, Phone, 0, tl, default, default, default)
            == new UiThickness(8, 16, 0, 0));
        Check(AndroidSafeArea.IncludeRoundedCorners(new(6, 8, 0, 15), full, Phone, 1, tl, default, default, default)
            == new UiThickness(16, 8, 0, 15));
        Check(AndroidSafeArea.IncludeRoundedCorners(new(4, 0, 0, 0), full, Phone, 0, tl, default, default, default)
            == new UiThickness(4, 23, 0, 0));

        // Window origin is independent of the display origin. Deduct only the
        // overlap still inside a surface already moved by its parent.
        UiRect inset = new(8, 6, 385, 770);
        var local = AndroidSafeArea.ToSurface(system, new(400, 800), inset);
        Check(local == new UiThickness(0, 26, 5, 24));
        Check(AndroidSafeArea.IncludeRoundedCorners(local, inset, Phone, 0, tl, default, new(360, 760, 40), default) == local);
        Check(AndroidSafeArea.IncludeRoundedCorners(default, inset, Phone, 0, tl, default, default, default)
            == new UiThickness(0, 10, 0, 0));
        Check(AndroidSafeArea.IncludeRoundedCorners(default, new(40, 0, 300, 300), Phone, 0, tl, default, default, default) == default);
        Check(AndroidSafeArea.IncludeRoundedCorners(system, UiRect.Empty, Phone, 0, tl, default, default, default) == system);
    }

    private static void Check(bool value, [CallerArgumentExpression(nameof(value))] string expression = "")
    {
        if (!value) throw new InvalidOperationException(expression);
    }
}
