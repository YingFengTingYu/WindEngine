using WindEngine.Resources;
using WindEngine.Input;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;
using WindEngine.UI.Scrolling;
using WindEngine.UI.Styling;

internal static class UiMarkdownTests
{
    internal static void Reader()
    {
        using var driver = TestGraphics.Create(new TestHost());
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

        const string flags = "🇨🇳🇺🇸";
        const string linkedFlags = "🇨[🇳🇺🇸](#x)";
        const string strongFlags = "🇨**🇳🇺🇸**";
        foreach (string source in new[] { linkedFlags, strongFlags })
        {
            var parsed = new UiMarkdownDocument(source);
            var layout = new UiMarkdownLayout(parsed, view.Style, 160, _ => null);
            var plain = layout.Runs.Single(r => r.Start == 0);
            var styled = layout.Runs.Single(r => r.Start == 2);
            Check(parsed.PlainText == flags && plain.Text == "🇨" && styled.Text == "🇳🇺🇸" &&
                ReferenceEquals(plain.Prepared, styled.Prepared) && plain.Prepared.HitMap.Cells.Select(c => c.End).SequenceEqual([4, 8]),
                "Formatting inside a flag preserves the original text and shapes full graphemes.");
            Check(styled.Bounds.Left == plain.Bounds.Right && plain.Bounds.Width > 0 && styled.Bounds.Width > 0 &&
                (source == linkedFlags ? styled.Link == 0 : styled.Face == UiMarkdownDocument.Face.Strong),
                "The portions of a flag on either side of a Markdown span retain their own hit and paint bounds.");
        }
        using var strongFont = app.Fonts.Create(16);
        var distinctFont = new UiMarkdownLayout(new(strongFlags), view.Style with { StrongFont = strongFont }, 160, _ => null);
        Check(distinctFont.Runs.Count == 3 && distinctFont.Runs.Take(2).All(r => r.Font == font && r.ShapedText == flags[..4]) &&
            distinctFont.Runs[2].Start == 4 && distinctFont.Runs[2].Font == strongFont,
            "A font change inside a grapheme takes effect at the next complete grapheme.");

        view.Markdown = linkedFlags;
        view.Measure(new(160, 80));
        view.Arrange(new(0, 0, 160, 80));
        var flagLink = view.Children.Single();
        var flagLinkBounds = flagLink.GetAbsoluteBounds();
        Check(view.HitTest(new(flagLinkBounds.Left + 0.1f, flagLinkBounds.Top + 1)) == flagLink &&
            view.HitTest(new(flagLinkBounds.Left - 0.1f, flagLinkBounds.Top + 1)) != flagLink,
            "Only the linked part of the combined flag is clickable.");
        view.SelectText(2, 1);
        Check(view.SelectedText == flags[..4], "Selection snaps to the whole grapheme across an inline boundary.");

        var inlineImage = new UiMarkdownLayout(new("![alt](icon)\u0301x"), view.Style, 160, view.ResolveImage);
        Check(inlineImage.Runs[0].Image != null && inlineImage.Runs[0].Length == 3 &&
            inlineImage.Runs[1].Text == "\u0301x" && inlineImage.Runs[1].Start == 3,
            "An attached mark cannot consume the adjacent resolved image or be swallowed by it.");

        view.Markdown = "[Hi](app:hi)";
        view.Measure(new(32, 32));
        view.Arrange(new(2, 2, 26, 20));
        DrawingContext g = app.Render.CreateGraphics();
        try
        {
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            g.Clear(Color.Black);
            view.DrawTree(g);
            driver.EndFrame();
            Check(driver.ReadFrame().IndexOfAnyExcept(unchecked((int)0xff000000)) >= 0 &&
                driver.ReadFrame()[0] == unchecked((int)0xff000000), "Native drawing should produce clipped text and link decoration.");
        }
        finally { g.PrepareForReuse(); }
    }

    internal static void StretchInScrollView()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var surface = driver.CreateRenderTarget(176, 128);
        var scroll = new UiScrollViewNode { RootServices = app.UI.Services, Layout = UiLayoutSpec.Fill() };
        var margin = new UiThickness(11, 5);
        var view = scroll.Add(new UiMarkdownNode
        {
            Font = font, Markdown = "部分常用文字需要换行。\n\n[链接](help:text)",
            Layout = new() { HorizontalAlignment = UiHorizontalAlignment.Stretch, Margin = margin }
        });
        var root = new UiRoot(scroll);
        var graphics = surface.GetGraphics(app.Render);
        try
        {
            float width = surface.Width - margin.Horizontal;
            var implicitAnchors = Draw(width, margin.Left);
            view.Layout = new() { AnchorMax = new(1, 0), HorizontalAlignment = UiHorizontalAlignment.Stretch, Margin = margin };
            var explicitAnchors = Draw(width, margin.Left);
            Check(implicitAnchors.SequenceEqual(explicitAnchors),
                "Implicit stretch and explicit full-width anchors paint the same Markdown rows.");

            float narrowWidth = surface.Width * .5f - margin.Horizontal;
            float narrowLeft = surface.Width * .25f + margin.Left;
            view.Layout = new() { Width = narrowWidth, Margin = margin, Offset = new(surface.Width * .25f, 0) };
            var fixedWidth = Draw(narrowWidth, narrowLeft);
            view.Layout = new() { AnchorMin = new(.25f, 0), AnchorMax = new(.75f, 0), Margin = margin };
            var anchoredWidth = Draw(narrowWidth, narrowLeft);
            Check(fixedWidth.SequenceEqual(anchoredWidth),
                "Partial anchors and an equivalent fixed-width column paint the same Markdown rows.");
        }
        finally { graphics.PrepareForReuse(); }

        int[] Draw(float width, float left)
        {
            root.UpdateViewport(surface.Width, surface.Height);
            graphics.Clear(Color.Transparent);
            root.Draw(graphics);
            var expected = new UiMarkdownLayout(new(view.Markdown), view.Style, width, _ => null);
            var link = view.Children.Single();
            Check(view.DesiredSize.Width == width && view.Bounds.Width == width && view.Bounds.X == left &&
                view.DesiredSize.Height == expected.Size.Height && view.Bounds.Height == view.DesiredSize.Height &&
                view.HitTest(link.GetAbsoluteBounds().Center) == link &&
                driver.ReadArgb(surface).Any(pixel => pixel != 0),
                "The resolved column width determines the measured height and the painted link remains hittable.");
            return driver.ReadArgb(surface);
        }
    }

    internal static void FractionalClipsMatchLinkHits()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var image = driver.CreateRenderTarget(64, 64);
        var style = new UiMarkdownStyle { Font = font, LinkColor = Color.Transparent, ActiveLinkColor = Color.Transparent,
            SelectionColor = new(255, 0, 0), RuleColor = Color.Transparent };
        const string source = "[甲甲甲](#link)";
        var view = new UiMarkdownNode { Style = style, Markdown = source, ScaleX = .01f };
        var scroll = new UiScrollViewNode { ScaleX = .1f, BounceEnabled = false };
        var insideScroll = scroll.Add(new UiMarkdownNode { Style = style, Markdown = source,
            Layout = UiLayoutSpec.Absolute(0, 0, 80, 45) });

        var g = image.GetGraphics(app.Render);
        try
        {
            view.Arrange(new(10.1f, 4, 80, 45));
            view.SelectText(0, view.PlainText.Length);
            CheckPaintAndHit(view, view.Children.Single(), 10, 9, "The Markdown viewport");

            scroll.Measure(new(8, 45));
            scroll.Arrange(new(20.1f, 4, 8, 45));
            scroll.SetScrollOffset(2, 0);
            Check(scroll.ScrollX == 2, "The narrow parent changes the painted and hittable position of the reader.");
            insideScroll.SelectText(0, insideScroll.PlainText.Length);
            CheckPaintAndHit(scroll, insideScroll.Children.Single(), 20, 9, "The scroll viewport");

            view.ScaleX = .02f;
            view.Markdown = "| [甲甲](#cell) | B |\n| --- | --- |\n| C | D |";
            view.Arrange(new(30.1f, 4, 90, 55));
            view.SelectText(view.PlainText.IndexOf('甲'), 2);
            CheckPaintAndHit(view, view.Children.Single(), 30, 14, "The Markdown table cell");
        }
        finally { g.PrepareForReuse(); }

        void CheckPaintAndHit(UiNode parent, UiNode link, int x, int y, string name)
        {
            g.Clear(Color.Black);
            parent.DrawTree(g);
            Check(parent.HitTest(new(x + .5f, y + .5f)) == link && parent.HitTest(new(x + 1.5f, y + .5f)) != link,
                $"{name} limits the link hit to the visible pixel.");
            int at = y * image.Width + x;
            Check((driver.ReadArgb(image)[at] >> 16 & 255) == 255 && (driver.ReadArgb(image)[at - 1] >> 16 & 255) == 0 &&
                (driver.ReadArgb(image)[at + 1] >> 16 & 255) == 0, $"{name} paints the same clipped selection as its hit area.");
        }
    }

    internal static void ScrollToLastLinkInNarrowViewport()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var surface = driver.CreateRenderTarget(208, 160);
        var screen = new UiNode { RootServices = app.UI.Services, Layout = UiLayoutSpec.Fill() };
        var panel = screen.Add(new UiPanelNode { Layout = UiLayoutSpec.Fill() });
        var scroll = panel.Add(new UiScrollViewNode());
        var view = scroll.Add(new UiMarkdownNode
        {
            Font = font, Layout = new() { AnchorMax = new(1, 0), Margin = new(7, 0, 7, 0) },
            Markdown = string.Concat(Enumerable.Repeat("甲乙丙丁戊己庚辛", 4)) + "\n\n[末尾](help:last)"
        });
        const int viewportWidth = 104, viewportHeight = 90, documentWidth = 90;
        var reference = new UiMarkdownLayout(new(view.Markdown), view.Style, documentWidth, _ => null);
        var root = new UiRoot(screen);
        var graphics = surface.GetGraphics(app.Render);
        try
        {
            scroll.Layout = new() { AnchorMin = new(.25f, 0), AnchorMax = new(.75f, 0), Height = viewportHeight };
            CheckViewport();
            panel.Layout = new() { AnchorMin = new(.25f, 0), AnchorMax = new(.75f, 1) };
            scroll.Layout = new() { AnchorMax = new(1, 0), Height = viewportHeight };
            CheckViewport();
        }
        finally { graphics.PrepareForReuse(); }

        void CheckViewport()
        {
            root.UpdateViewport(surface.Width, surface.Height);
            Check(scroll.ViewportSize == new UiSize(viewportWidth, viewportHeight) &&
                view.DesiredSize.Width == documentWidth && view.Bounds.Width == documentWidth &&
                scroll.ContentSize.Height == reference.Size.Height && scroll.ContentSize.Height > viewportHeight,
                "Wrapped text contributes its full height to the scroll extent at the resolved viewport width.");
            scroll.ScrollToBottom();
            var link = view.Children.Single();
            UiRect footer = link.GetAbsoluteBounds();
            var position = new UiPoint((int)footer.Center.X, (int)footer.Center.Y);
            Check(scroll.ScrollY == reference.Size.Height - viewportHeight && scroll.GetAbsoluteBounds().Contains(position) &&
                screen.HitTest(position) == link,
                "The last link can be reached at the bottom of the scrollbar range.");

            graphics.Clear(Color.Transparent);
            root.Draw(graphics);
            var readback = driver.ReadArgb(surface);
            bool painted = false;
            for (int y = (int)footer.Top; y < (int)footer.Bottom; y++)
            for (int x = (int)footer.Left; x < (int)footer.Right; x++)
                painted |= readback[y * surface.Width + x] != 0;
            string destination = null;
            view.LinkActivated = value => destination = value;
            root.MouseDown((int)position.X, (int)position.Y, 0, 1);
            root.MouseUp((int)position.X, (int)position.Y, 0, 1);
            root.InputRouter.SetFocus(null);
            Check(painted && destination == "help:last", "The last link is painted and activates at its displayed position.");
        }
    }

    internal static void VisualSelection()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        string copied = null;
        var view = new UiMarkdownNode { RootServices = app.UI.Services, Font = font, CopyRequested = value => copied = value };
        var root = new UiRoot(view);
        root.UpdateViewport(220, 64);

        void Click(float x, float y)
        {
            var point = new UiPoint(x, y);
            foreach (var phase in new[] { UiPointerPhase.Down, UiPointerPhase.Up })
                root.InputRouter.HandlePointer(new(UiPointerKind.Mouse, 0, point, point, UiPointerButton.Primary, phase, 0, true));
        }

        foreach (string source in new[] { "AאבB", "Aא**ב**B", "A 🇨[🇳](#flag) Z" })
        {
            view.Markdown = source;
            view.Arrange(new(0, 0, 220, 64));
            var map = font.LayoutText(view.PlainText).Lines.Single().HitMap;
            foreach (var cell in map.Cells)
            foreach (float portion in new[] { .25f, .75f })
            {
                float x = cell.Left + (cell.Right - cell.Left) * portion;
                var anchor = map.HitTestCaret(x);
                foreach (var (key, direction) in new[] { (KeyCode.Left, -1), (KeyCode.Right, 1) })
                {
                    Click(x, 5);
                    Check(view.SelectionStart == anchor.Offset && view.SelectionLength == 0,
                        $"The pointer maps to the displayed grapheme in {source}.");
                    var end = map.MoveCaret(anchor, direction);
                    app.UI.Services.KeyDown[(int)KeyCode.Shift] = true;
                    root.KeyDown(key);
                    app.UI.Services.KeyDown[(int)KeyCode.Shift] = false;
                    int start = Math.Min(anchor.Offset, end.Offset), length = Math.Abs(end.Offset - anchor.Offset);
                    Check(view.SelectionStart == start && view.SelectionLength == length,
                        $"Shift+{key} follows the full visual line through {source} at {anchor}: expected {end}, selected {view.SelectionStart}..{view.SelectionStart + view.SelectionLength}.");
                    copied = null;
                    Check(view.CopySelection() == (length > 0) && copied == (length > 0 ? view.PlainText.Substring(start, length) : null),
                        "The copied text matches the selected source graphemes.");
                }
            }
        }

        view.ResolveImage = _ => app.Render.WhiteImage;
        view.Markdown = "א![alt](icon)ב";
        view.Arrange(new(0, 0, 220, 64));
        var layout = new UiMarkdownLayout(new(view.Markdown), view.Style, 220, view.ResolveImage);
        var image = layout.Runs.Single(r => r.Image != null);
        Check(image.RightToLeft == true, "The inline object resolves to the RTL run direction.");
        Click(image.Bounds.Left + .25f * image.Bounds.Width, image.Bounds.Top + .5f * image.Bounds.Height);
        Check(view.SelectionStart == image.Start + image.Length, "The visual left of an RTL object is after its alternative text.");
        Click(image.Bounds.Left + .75f * image.Bounds.Width, image.Bounds.Top + .5f * image.Bounds.Height);
        Check(view.SelectionStart == image.Start, "The visual right of an RTL object is before its alternative text.");
    }

    internal static void PaintSelectionCoverageOnce()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var asset = new EngineResources(app.Resources).NotoSansCjk.Load();
        using var data = new FontCache(app.Render);
        var face = data.Sources.LoadResidentFace(asset.Value.Bytes, 2);
        using var font = new TrueTypeFont(22, 0, new FontStyleDefinition { Font = "Markdown selection", Spacing = -8 }, data, _ => face);
        using var icon = driver.CreateRenderTarget(12, 12);
        var iconGraphics = icon.GetGraphics(app.Render);
        iconGraphics.Clear(Color.Transparent);
        iconGraphics.SetColor(new(0, 0, 255));
        iconGraphics.FillRect(6, 0, 6, 12);
        iconGraphics.PrepareForReuse();
        using var image = driver.CreateRenderTarget(100, 65);
        var graphics = image.GetGraphics(app.Render);
        var view = new UiMarkdownNode { RootServices = app.UI.Services, ResolveImage = _ => icon,
            Style = new() { Font = font, TextColor = Color.Transparent, SelectionColor = new(255, 0, 0, 128) } };
        var root = new UiRoot(view);
        try
        {
            view.Markdown = "甲\u202ei\u202c";
            var layout = new UiMarkdownLayout(new(view.Markdown), view.Style, image.Width, view.ResolveImage);
            Check(layout.Runs[1].Bounds.Left < layout.Runs[0].Bounds.Right && layout.GetLineHitMap(0).Selection(0, view.PlainText.Length).Count() == 1,
                "Expected one selection interval across overlapping runs on the retained line.");
            Paint();
            Check(Red(5, 5) == 128 && Red(16, 5) == 128 && Red(22, 5) == 0,
                "The highlighted area must match the retained selection and blend once even where glyph cells overlap.");

            view.Markdown = "甲![图](icon)";
            var withImage = new UiMarkdownLayout(new(view.Markdown), view.Style, image.Width, view.ResolveImage);
            var picture = withImage.Runs.Single(run => run.Image != null).Bounds;
            Check(picture.Left + 2 < withImage.Runs[0].Bounds.Right, "Expected a transparent part of the image to overlap the selected text.");
            Paint();
            int y = (int)picture.Top + 3, transparentX = (int)picture.Left + 2, blueX = (int)picture.Left + 9;
            Check(Red(transparentX, y) == 128 && Red(blueX, y) == 128 && (driver.ReadArgb(image)[y * image.Width + blueX] & 255) == 127,
                "Inline images tint after painting, with the same selection opacity across transparent overlap.");
        }
        finally { graphics.PrepareForReuse(); }

        void Paint()
        {
            root.UpdateViewport(image.Width, image.Height);
            view.SelectText(0, view.PlainText.Length);
            graphics.Clear(Color.Black);
            view.DrawTree(graphics);
        }

        int Red(int x, int y) => driver.ReadArgb(image)[y * image.Width + x] >> 16 & 255;
    }

    internal static void HitWrappedRows()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var view = new UiMarkdownNode { RootServices = app.UI.Services, Font = font };
        var root = new UiRoot(view);

        foreach (bool hardBreak in new[] { false, true })
        {
            view.Markdown = hardBreak ? "甲乙丙丁戊己  \n短" : "甲乙丙丁";
            int width = hardBreak ? 180 : (int)MathF.Ceiling(font.LayoutText("甲乙").Width + 1);
            root.UpdateViewport(width, 64);
            var layout = font.LayoutText(view.PlainText, width, lineSpacing: font.LayoutHeight);
            Check(layout.Lines.Count == 2, "The reader displays two text rows.");
            var second = layout.Lines[1];
            UiPoint target = hardBreak ? new(layout.Lines[0].Width - .25f, second.Top + font.LayoutHeight / 2)
                : new(.25f, second.Top);
            int expected = layout.HitTestCaret(target.X, target.Y).Offset;
            void Pointer(UiPointerPhase phase, UiPoint point) => root.InputRouter.HandlePointer(new(UiPointerKind.Mouse, 0,
                point, point, UiPointerButton.Primary, phase, 0, true));

            Pointer(UiPointerPhase.Down, target);
            Pointer(UiPointerPhase.Up, target);
            Check(view.SelectionStart == expected && view.SelectionLength == 0,
                $"A click on the second row follows its displayed position (hardBreak={hardBreak}): expected {expected}, got {view.SelectionStart}.");

            Pointer(UiPointerPhase.Down, new(.25f, 4));
            Pointer(UiPointerPhase.Move, target);
            Pointer(UiPointerPhase.Up, target);
            Check(view.SelectedText == view.PlainText[..expected], "Dragging across rows uses the same hit as a click.");
        }
    }

    internal static void ReverseAcrossParagraphs()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var view = new UiMarkdownNode { RootServices = app.UI.Services, Font = font };
        var root = new UiRoot(view);
        root.UpdateViewport(180, 90);
        foreach (bool rtl in new[] { false, true })
        {
            view.Markdown = rtl ? "אב\n\nAB" : "AB\n\nאב";
            view.Arrange(new(0, 0, 180, 90));
            var first = font.LayoutText(view.PlainText[..2]).Lines[0];
            var last = font.LayoutText(view.PlainText[4..]).Lines[0];
            var origin = new UiPoint(rtl ? .25f : first.Width - .25f, 5);
            foreach (var phase in new[] { UiPointerPhase.Down, UiPointerPhase.Up })
                root.InputRouter.HandlePointer(new(UiPointerKind.Mouse, 0, origin, origin, UiPointerButton.Primary, phase, 0, true));
            int start = first.HitMap.HitTest(origin.X);
            int target = 4 + last.HitMap.HitTest(rtl ? float.PositiveInfinity : float.NegativeInfinity);
            Check(view.SelectionStart == start && view.SelectionLength == 0, "The pointer lands on the first paragraph's exit edge.");

            app.UI.Services.KeyDown[(int)KeyCode.Shift] = true;
            try
            {
                root.KeyDown(rtl ? KeyCode.Left : KeyCode.Right);
                Check(view.SelectedText == view.PlainText[start..target], "Shift enters the next paragraph through the adjacent visual edge.");
                root.KeyDown(rtl ? KeyCode.Right : KeyCode.Left);
                Check(view.SelectionStart == start && view.SelectionLength == 0,
                    $"The opposite arrow retraces the same paragraph boundary (rtl={rtl}).");
            }
            finally { app.UI.Services.KeyDown[(int)KeyCode.Shift] = false; }
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
