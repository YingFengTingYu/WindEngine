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

    public static void RoundedCorners()
    {
        var insets = new UiThickness(4, 0, 0, 10);
        var tl = new AndroidSafeArea.Corner(40, 40, 40);
        var tr = new AndroidSafeArea.Corner(360, 40, 40);
        var br = new AndroidSafeArea.Corner(360, 160, 40);
        var bl = new AndroidSafeArea.Corner(40, 160, 40);
        Check(AndroidSafeArea.IncludeRoundedCorners(insets, 400, 200,
            default, default, default, default) == insets);
        var merged = AndroidSafeArea.IncludeRoundedCorners(insets, 400, 200, tl, tr, br, bl);
        Check(merged == new UiThickness(12, 12, 12, 12));
        var covered = new UiThickness(50, 0, 40, 35);
        Check(AndroidSafeArea.IncludeRoundedCorners(covered, 400, 200, tl, tr, br, bl) == covered);
        var bottomOnly = AndroidSafeArea.IncludeRoundedCorners(
            new UiThickness(0, 0, 0, 40), 400, 200, tl, tr, br, bl);
        Check(bottomOnly == new UiThickness(12, 12, 12, 40));
        var single = AndroidSafeArea.IncludeRoundedCorners(
            UiThickness.Zero, 400, 200, default, default, new(358, 162, 40), default);
        Check(single == new UiThickness(0, 0, 14, 10));
    }

    private static void Check(bool value, [CallerArgumentExpression(nameof(value))] string expression = "")
    {
        if (!value) throw new InvalidOperationException(expression);
    }
}
