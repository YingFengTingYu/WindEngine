using WindEngine;
using WindEngine.UI;

internal static class UiMarkdownTests
{
    internal static void Reader()
    {
        using var driver = new SoftwareGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(12);
        var view = new UiMarkdownNode { Font = font };
        int resolves = 0;
        view.ResolveImage = name => { resolves++; return name == "icon" ? app.Render.WhiteImage : null; };
        view.Markdown = "# 标题\n\n> **粗体**和*强调*\n\n3. `code`\n4. ![图标](icon) ![替代](missing)\n\n---\n\n```cs\n  a < b\n```";
        view.Measure(new(180, 300));
        float wide = view.DesiredSize.Height;
        view.Measure(new(36, 300));
        Check(view.DesiredSize.Height > wide && resolves == 2, "Reflow should wrap text and reuse resolved images.");
        var doc = new UiMarkdownDocument(view.Markdown);
        Check(doc.Paragraphs.Any(p => p.Heading == 1) && doc.Paragraphs.Any(p => p.Quotes == 1) &&
            doc.Paragraphs.Any(p => p.Marker == "3.") && doc.Paragraphs.Any(p => p.Rule) &&
            doc.Paragraphs.Any(p => p.Code && p.Spans[0].Text.Contains("  a < b")), "Block structure and code indentation.");
        view.Markdown = "x [A long mixed **label**](help:items) [其他][ref]\n\n[ref]: #more";
        view.Measure(new(53, 300));
        view.Arrange(new(0, 0, 53, view.DesiredSize.Height));
        var root = new UiRoot(view);
        Check(view.Children.Count == 2 && view.Children[0].AccessibleName == "A long mixed label", "One focus target per logical link.");
        var link = view.Children[0];
        var hit = new List<UiPoint>();
        UiPoint? gap = null;
        for (int y = 0; y < view.Bounds.Height; y++)
        for (int x = 0; x < view.Bounds.Width; x++)
        {
            UiPoint point = new(x + 0.5f, y + 0.5f);
            if (view.HitTest(point) == link) hit.Add(point);
            else if (link.GetAbsoluteBounds().Contains(point)) gap = point;
        }
        Check(hit.Count > 0 && gap.HasValue, "A wrapped link should have hittable glyphs and a non-clickable gap.");
        List<string> calls = [];
        var router = root.InputRouter;
        void Pointer(UiPointerPhase phase, UiPoint p) => router.HandlePointer(new(UiPointerKind.Touch, 5, p, p,
            UiPointerButton.Primary, phase, 0, true));
        Pointer(UiPointerPhase.Down, hit[0]);
        Pointer(UiPointerPhase.Up, hit[0]);
        view.LinkActivated = calls.Add;
        Pointer(UiPointerPhase.Down, hit[0]);
        Pointer(UiPointerPhase.Up, gap.Value);
        Pointer(UiPointerPhase.Down, hit[^1]);
        Pointer(UiPointerPhase.Cancel, hit[^1]);
        Pointer(UiPointerPhase.Up, hit[^1]);
        Check(calls.Count == 0, "Outside releases and canceled contacts do not invoke the delegate.");
        Pointer(UiPointerPhase.Down, hit[^1]);
        Pointer(UiPointerPhase.Up, hit[^1]);
        router.SetFocus(view.Children[1]);
        root.KeyDown(KeyCode.Space);
        Check(calls.SequenceEqual(["help:items", "#more"]), "Pointer and keyboard must deliver the original destination once.");
        view.Markdown = "plain";
        Check(!router.HandleCommand(UiCommand.Activate) && calls.Count == 2, "A replaced document must discard old link targets.");

        view.Markdown = "[Hi](app:hi)";
        view.Measure(new(32, 32));
        view.Arrange(new(2, 2, 26, 20));
        Graphics g = app.Render.CreateGraphics();
        try
        {
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            g.Clear(Color.Black);
            view.DrawTree(g);
            driver.EndFrame();
            Check(driver.Framebuffer.IndexOfAnyExcept(unchecked((int)0xff000000)) >= 0 &&
                driver.Framebuffer[0] == unchecked((int)0xff000000), "Native drawing should produce clipped text and link decoration.");
        }
        finally { g.PrepareForReuse(); }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
