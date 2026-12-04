using WindEngine;
using WindEngine.UI;

internal static class UiBasicControlTests
{
    internal static void ProgressBar()
    {
        var track = new Color(24, 30, 38);
        var fill = new Color(92, 162, 208);
        var progress = new UiProgressBarNode { TrackColor = track, FillColor = fill, AccessibleName = "Loading" };
        progress.SetRange(-50, 50);
        progress.Measure(new(24, 32));
        Check(progress.DesiredSize.Width == 24 && progress.DesiredSize.Height == 8, "Horizontal progress measurement.");
        progress.Arrange(new(2, 2, 20, 16));
        Check(progress.HitTest(new(3, 3)) == null && !progress.Focusable, "Progress should leave input to its parent.");
        Check(progress.GetAccessibilityInfo().Role == AccessibilityRole.ProgressBar &&
            progress.GetAccessibilityInfo().Value == 0.5f.ToString("P0"), "Read progress as a localized percentage.");
        using var frame = new ControlFrame();
        frame.Draw(progress);
        Check(frame.Pixel(11, 5) == fill.ToInt() && frame.Pixel(12, 5) == track.ToInt(), "Horizontal fill boundary.");
        progress.Orientation = UiOrientation.Vertical;
        progress.Measure(new(24, 32));
        Check(progress.DesiredSize.Width == 8 && progress.DesiredSize.Height == 32, "Vertical progress measurement.");
        frame.Draw(progress);
        Check(frame.Pixel(8, 9) == track.ToInt() && frame.Pixel(8, 10) == fill.ToInt(), "Vertical fills upwards.");
        progress.Value = 300;
        frame.Draw(progress);
        Check(progress.Value == 50 && frame.Pixel(3, 2) == fill.ToInt(), "Clamp and draw full progress.");
        progress.SetRange(5, 5);
        frame.Draw(progress);
        Check(progress.Value == 5 && frame.Pixel(3, 17) == track.ToInt(), "Empty range draws only its track.");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private sealed class ControlFrame : IDisposable
    {
        private readonly SoftwareGraphicsDriver driver = new(new TestHost());
        private readonly TestApp app;
        private readonly Graphics graphics;

        public ControlFrame()
        {
            app = new TestApp(driver);
            app.Initialize();
            graphics = app.Render.CreateGraphics();
        }

        public void Draw(UiNode node)
        {
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            graphics.Clear(Color.Black);
            node.DrawTree(graphics);
            driver.EndFrame();
        }

        public uint Pixel(int x, int y) => unchecked((uint)driver.Framebuffer[y * 32 + x]);

        public void Dispose()
        {
            graphics.PrepareForReuse();
            app.Dispose();
            driver.Dispose();
        }
    }
}
