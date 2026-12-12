using WindEngine.Graphics.Drawing;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Text;
using WindEngine.Text.Vertical;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Layout;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;

internal static class FontRenderingContractTests
{
    private sealed class TextNode : UiNode
    {
        internal void Paint(DrawingContext g, Font font, string text, float x, float baseline, bool centered)
        {
            if (centered) DrawCenteredText(g, font, text, Color.White, new(x, baseline));
            else DrawText(g, font, text, Color.White, new(x, baseline));
        }
    }

    private sealed class DirectionalFont : Font
    {
        protected internal override float MeasureRun(string text, bool? rightToLeft) => text.Length * (rightToLeft == true ? 9 : 6);
        protected internal override TextHitMap GetTextHitMap(string text, bool? rightToLeft)
        {
            bool rtl = rightToLeft == true;
            int width = rtl ? 9 : 6;
            return new(Enumerable.Range(0, text.Length).Select(i =>
            {
                int left = (rtl ? text.Length - 1 - i : i) * width;
                return new TextCell(i, i + 1, left, left + width, rtl);
            }));
        }
        protected internal override void DrawRun(DrawingContext g, float x, float y, string text, Color color, FRect clip, bool? rightToLeft) =>
            g.FillRect((int)x, (int)y, (int)MeasureRun(text, rightToLeft), 1);
        protected internal override void DrawRunMatrix(DrawingContext g, Transform2D matrix, string text, Color color, bool? rightToLeft) =>
            g.FillRect((int)matrix.M02, (int)matrix.M12, (int)(MeasureRun(text, rightToLeft) * matrix.M00), (int)matrix.M11);
    }

    public static void AlignedUnwrappedDrawing()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var surface = driver.CreateRenderTarget(180, 100);
        var g = surface.GetGraphics(app.Render);
        try
        {
            font.ScaleX = 1.25f;
            font.ScaleY = 1.2f;
            const int width = 128, left = 10, baseline = 31;
            const string text = "AV甲\nאב";
            g.SetFont(font);
            g.SetColor(Color.White);
            g.Translate(7, 4);
            g.SetClipRect(0, 0, 145, 78);
            foreach (var (justification, alignment) in new[] { (0, TextAlignment.Center), (1, TextAlignment.Right) })
            {
                var layout = font.LayoutText(text, width, wrap: false, alignment: alignment);
                if (layout.Lines[0].Fragments[0].X == layout.Lines[1].Fragments[0].X)
                    throw new Exception("The two rows need different horizontal offsets.");
                g.Clear(Color.Transparent);
                g.DrawText(layout, left, baseline - layout.Lines[0].Baseline);
                var expected = driver.ReadArgb(surface);
                g.Clear(Color.Transparent);
                int measured = g.WriteString("^FFFFFF^" + text, left, baseline, width, justification, drawString: false);
                if (driver.ReadArgb(surface).Any(pixel => pixel != 0)) throw new Exception("Measuring text painted pixels.");
                int drawn = g.WriteString("^FFFFFF^" + text, left, baseline, width, justification);
                if (measured != (int)MathF.Ceiling(layout.Width) || drawn != measured || !expected.Any(pixel => pixel != 0) ||
                    !expected.SequenceEqual(driver.ReadArgb(surface)))
                    throw new Exception($"Unwrapped {alignment} drawing and measurements must agree with the retained rows.");
            }
        }
        finally { g.PrepareForReuse(); }
    }

    public static void LayerOrderAcrossRuns()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var source = FontFixture.Open("UprightCaretFixture.ttf");
        using var bytes = new MemoryStream();
        source.CopyTo(bytes);
        var face = data.Sources.LoadFace(bytes.ToArray());
        var shadow = new FontLayerDefinition { Color = [255, 0, 0, 255], ColorMode = "fixed_rgb", Offset = [-24, -10] };
        using var font = new TrueTypeFont(40, 0, new FontStyleDefinition { Layers = [shadow, new()], LineSpacingOffset = -30 }, data, _ => face);
        using var shadowOnly = new TrueTypeFont(40, 0, new FontStyleDefinition { Layers = [shadow], LineSpacingOffset = -30 }, data, _ => face);
        using var bodyOnly = new TrueTypeFont(40, 0, new FontStyleDefinition { LineSpacingOffset = -30 }, data, _ => face);
        using var surface = driver.CreateRenderTarget(196, 110);
        var g = surface.GetGraphics(app.Render);
        try
        {
            const string text = "AA\u202e一\u202cA\nAA";
            const string colored = "A^00FF00^A\u202e一\u202cA\nAA";
            const int x = 32, y = 54;
            var layout = font.LayoutText(text);
            if (layout.Lines.Count != 2 || layout.Lines[0].Fragments.Count < 2)
                throw new Exception("Expected bidirectional fragments on adjacent rows.");

            var layers = Pixels(() =>
            {
                font.DrawStringLayer(g, x, y, text, Color.White, 0);
                font.DrawStringLayer(g, x, y, text, Color.White, 1);
            });
            Check(layers, () => g.DrawStringF(text, x, y), "direct drawing");
            Check(layers, () => g.DrawText(layout, x, y - layout.Lines[0].Baseline), "retained drawing");
            var rebuilt = new TextLayout(layout.Lines, layout.Width, layout.Height);
            Check(layers, () => g.DrawText(rebuilt, x, y - layout.Lines[0].Baseline), "drawing a layout rebuilt from the retained rows");
            var run = new TextRunCache().Get(font, text);
            Check(layers, () => g.DrawPreparedRun(run, x, y, 1, 1), "cached block drawing");

            var matrix = new Transform2D(1.1f, -.17f, x, .12f, .95f, y, 0, 0, 1);
            var transformed = Pixels(() =>
            {
                font.DrawStringMatrixLayer(g, 0, 0, text, Color.White, 0, matrix);
                font.DrawStringMatrixLayer(g, 0, 0, text, Color.White, 1, matrix);
            });
            Check(transformed, () => g.DrawStringMatrix(text, matrix), "matrix drawing");

            var scale = new Transform2D(1.25f, 0, x, 0, 1.5f, y, 0, 0, 1);
            var scaled = Pixels(() =>
            {
                font.DrawStringMatrixLayer(g, 0, 0, text, Color.White, 0, scale);
                font.DrawStringMatrixLayer(g, 0, 0, text, Color.White, 1, scale);
            });
            Check(scaled, () => g.DrawPreparedRun(run, x, y, 1.25f, 1.5f), "scaled cached block drawing");

            var coloredLayers = Pixels(() => { DrawTagged(shadowOnly); DrawTagged(bodyOnly); });
            Check(coloredLayers, () => DrawTagged(font), "colored drawing");
            var wrappedLayers = Pixels(() => { DrawTagged(shadowOnly, true); DrawTagged(bodyOnly, true); });
            Check(wrappedLayers, () => DrawTagged(font, true), "wrapped colored drawing");

            void DrawTagged(Font selected, bool wrap = false)
            {
                g.SetFont(selected);
                g.SetColor(Color.White);
                g.WriteColoredString = true;
                if (wrap) g.DrawStringWordWrapped(colored, x, y, wrapWidth: 49);
                else g.DrawStringColor(colored, x, y);
            }

            int[] Pixels(Action paint)
            {
                g.Clear(Color.Transparent);
                g.SetFont(font);
                g.SetColor(Color.White);
                paint();
                return driver.ReadArgb(surface);
            }

            void Check(int[] expected, Action paint, string operation)
            {
                if (!expected.Any(pixel => pixel != 0) || !expected.SequenceEqual(Pixels(paint)))
                    throw new Exception($"{operation} must paint each font layer across every run before painting the next layer.");
            }
        }
        finally { g.PrepareForReuse(); }
    }

    public static void MarkdownLayerOrder()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var data = new FontCache(app.Render);
        using var source = FontFixture.Open("UprightCaretFixture.ttf");
        using var bytes = new MemoryStream();
        source.CopyTo(bytes);
        var face = data.Sources.LoadFace(bytes.ToArray());
        var shadow = new FontLayerDefinition { Color = [255, 0, 0, 255], ColorMode = "fixed_rgb", Offset = [-24, 0] };
        using var font = new TrueTypeFont(40, 0, new FontStyleDefinition { Layers = [shadow, new()] }, data, _ => face);
        using var shadowOnly = new TrueTypeFont(40, 0, new FontStyleDefinition { Layers = [shadow] }, data, _ => face);
        using var bodyOnly = new TrueTypeFont(40, 0, new FontStyleDefinition(), data, _ => face);
        using var transparent = new TrueTypeFont(40, 0, new FontStyleDefinition { Color = [255, 255, 255, 0] }, data, _ => face);
        using var surface = driver.CreateRenderTarget(180, 90);
        var g = surface.GetGraphics(app.Render);
        try
        {
            var cases = new[] { ("AA\u202e一\u202cA", false), ("AA\u202e**一**\u202cA", false),
                ("AA\u202e*一*\u202cA", false), ("**AA**\u202e一\u202cA", true) };
            foreach (var (text, singleLayerStrong) in cases)
            {
                var node = new UiMarkdownNode { RootServices = app.UI.Services, Markdown = text };
                var root = new UiRoot(node);
                g.Clear(Color.Transparent);
                Paint(shadowOnly, singleLayerStrong ? transparent : null);
                Paint(bodyOnly, singleLayerStrong ? bodyOnly : null);
                var expected = driver.ReadArgb(surface);
                g.Clear(Color.Transparent);
                Paint(font, singleLayerStrong ? bodyOnly : null);
                if (!expected.Any(pixel => pixel != 0) || !expected.SequenceEqual(driver.ReadArgb(surface)))
                    throw new Exception($"Markdown must paint lower layers across styled and directional runs before their foreground ({text}).");

                void Paint(Font selected, Font strong)
                {
                    node.Style = new() { Font = selected, StrongFont = strong, EmphasisColor = Color.White };
                    root.UpdateViewport(surface.Width, surface.Height);
                    node.DrawTree(g);
                }
            }
        }
        finally { g.PrepareForReuse(); }
    }

    public static void MatrixTextColor()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var surface = driver.CreateRenderTarget(160, 90);
        var g = surface.GetGraphics(app.Render);
        try
        {
            const string text = "AV甲👩‍💻";
            var matrix = new Transform2D(1.25f, -.2f, 25, .15f, .9f, 38, 0, 0, 1);
            var parent = new Color(120, 180, 96, 128);
            var child = new Color(210, 170, 90, 224);
            var expectedColor = new Color(parent.Red * child.Red / 255, parent.Green * child.Green / 255,
                parent.Blue * child.Blue / 255, parent.Alpha * child.Alpha / 255);
            g.SetFont(font);
            g.SetClipRect(15, 8, 106, 65);

            int[] Draw(Color? color = null)
            {
                g.Clear(Color.Transparent);
                g.DrawStringMatrix(text, matrix, color: color);
                return driver.ReadArgb(surface);
            }

            g.SetColor(child);
            var ordinary = Draw();
            g.SetColor(parent);
            g.PushColorMult();
            g.SetColor(child);
            var multiplied = Draw(expectedColor);
            if (!multiplied.Any(pixel => pixel != 0) || multiplied.SequenceEqual(ordinary) || !Draw().SequenceEqual(multiplied))
                throw new Exception("Matrix text must inherit the current multiplied color and opacity.");
            if (!Draw(child).SequenceEqual(ordinary)) throw new Exception("An explicit matrix tint must be used as supplied.");
            g.PopColorMult();
            if (!Draw().SequenceEqual(ordinary)) throw new Exception("Popping the color multiplier must restore the default matrix tint.");
        }
        finally { g.PrepareForReuse(); }
    }

    public static void ColoredTextLiterals()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        using var surface = driver.CreateRenderTarget(192, 95);
        var g = surface.GetGraphics(app.Render);
        try
        {
            g.SetFont(font);
            foreach (bool wrap in new[] { false, true })
            foreach (var (source, visible) in new[] { ("x^2 + y == 5", "x^2 + y == 5"), ("A^123456xB", "A^123456xB"),
                ("A^BADHEX^B", "A^BADHEX^B"), ("A^ABCDEF", "A^ABCDEF"), ("A^^B^", "A^B^"), ("A^FFFFFF^B^oldclr^C", "ABC") })
                Compare(source, visible, wrap);
            Compare("A^B C", "A^", true, 2);
            Compare("A^^B C", "A^", true, 3);

            void Compare(string source, string visible, bool wrap, int maxChars = -1)
            {
                var expected = Draw(visible, wrap, colorTags: false, -1);
                var actual = Draw(source, wrap, colorTags: true, maxChars);
                if (actual.Width != expected.Width || actual.Height != expected.Height || !expected.Pixels.Any(pixel => pixel != 0) ||
                    !actual.Pixels.SequenceEqual(expected.Pixels))
                    throw new Exception($"The visible text of '{source}' should be '{visible}' (wrap={wrap}, maxChars={maxChars}).");
            }

            (int Width, int Height, int[] Pixels) Draw(string text, bool wrap, bool colorTags, int maxChars)
            {
                g.Clear(Color.Transparent);
                g.SetColor(Color.White);
                g.WriteColoredString = colorTags;
                int width = 0, height = 0;
                if (wrap) height = g.WriteWordWrapped(new(5, 6, 82, 80), text, -1, -1, ref width, maxChars);
                else width = g.DrawStringColor(text, 5, 30);
                return (width, height, driver.ReadArgb(surface));
            }
        }
        finally { g.PrepareForReuse(); }
    }

    public static void LabelLayoutConstraints()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var surface = driver.CreateRenderTarget(240, 220);
        var graphics = surface.GetGraphics(app.Render);
        const string text = "甲乙丙丁戊己";
        var padding = new UiThickness(4, 3);
        float twoCharacters = font.LayoutText("甲乙").Width + padding.Horizontal;

        try
        {
            CheckHorizontal(new() { MaxWidth = twoCharacters }, 240, twoCharacters, "Maximum width");
            CheckHorizontal(new() { Width = 160, MaxWidth = twoCharacters }, 240, twoCharacters, "Clamped explicit width");
            CheckHorizontal(new() { MinWidth = twoCharacters }, 32, twoCharacters, "Minimum width");
            CheckHorizontal(new() { AnchorMax = new(.5f, 0), Margin = new(60, 0, 8, 0) }, 240, 52, "Anchored width and margins");
            CheckHorizontal(new() { HorizontalAlignment = UiHorizontalAlignment.Stretch, Margin = new(60, 0, 128, 0) },
                240, 52, "Implicit stretch width and margins");

            var column = MakeLabel();
            column.VerticalColumns = VerticalColumnOrder.RightToLeft;
            column.Layout = new() { AnchorMax = new(0, .5f), Margin = new(0, 50, 0, 16) };
            var root = Arrange(column, 240);
            const float columnHeight = 44;
            var vertical = font.LayoutVerticalText(text, columnHeight - padding.Vertical);
            if (vertical.GetCaretPosition(new(0)).X == vertical.GetCaretPosition(new(text.Length)).X ||
                column.DesiredSize.Width != vertical.Width + padding.Horizontal ||
                column.Bounds.Width != column.DesiredSize.Width || column.Bounds.Height != columnHeight)
                throw new Exception("Vertical measurement uses the anchored height including margins.");

            ComparePixels(root, () => font.DrawVertical(graphics, vertical, column.Bounds.X + padding.Left, column.Bounds.Y + padding.Top, Color.White),
                "Anchored height and margins");
            column.Layout = new() { VerticalAlignment = UiVerticalAlignment.Stretch, Margin = new(0, 50, 0, 126) };
            root.UpdateViewport(surface.Width, surface.Height);
            if (column.Bounds.Height != columnHeight || column.Bounds.Width != vertical.Width + padding.Horizontal)
                throw new Exception("Implicit vertical stretch retains the measured column geometry.");
            ComparePixels(root, () => font.DrawVertical(graphics, vertical, column.Bounds.X + padding.Left, column.Bounds.Y + padding.Top, Color.White),
                "Implicit stretch height and margins");
        }
        finally { graphics.PrepareForReuse(); }

        UiLabelNode MakeLabel() => new()
        {
            Font = font, Text = text, Padding = padding, Wrapping = UiTextWrapping.Wrap,
            VerticalAlignment = UiVerticalAlignment.Top
        };

        UiRoot Arrange(UiLabelNode label, int viewportWidth)
        {
            var panel = new UiNode { Layout = UiLayoutSpec.Fill(), RootServices = app.UI.Services };
            panel.Add(label);
            var root = new UiRoot(panel);
            root.UpdateViewport(viewportWidth, surface.Height);
            return root;
        }

        void CheckHorizontal(UiLayoutSpec spec, int viewportWidth, float width, string name)
        {
            var label = MakeLabel();
            label.Layout = spec;
            var root = Arrange(label, viewportWidth);
            var expected = font.LayoutText(text, width - padding.Horizontal, lineSpacing: font.LayoutHeight + label.LineSpacing);
            if (expected.Lines.Count <= 1 || label.Bounds.Width != width ||
                label.DesiredSize.Height != expected.Height + padding.Vertical || label.Bounds.Height != label.DesiredSize.Height)
                throw new Exception($"{name} must measure the height of the wrapped rows drawn at that width.");

            ComparePixels(root, () => graphics.DrawText(expected, label.Bounds.X + padding.Left, label.Bounds.Y + padding.Top), name);
        }

        void ComparePixels(UiRoot root, Action drawReference, string name)
        {
            graphics.Clear(Color.Transparent);
            graphics.SetColor(Color.White);
            drawReference();
            var expectedPixels = driver.ReadArgb(surface);
            graphics.Clear(Color.Transparent);
            root.Draw(graphics);
            if (!expectedPixels.Any(pixel => pixel != 0) || !expectedPixels.SequenceEqual(driver.ReadArgb(surface)))
                throw new Exception($"{name} must paint the same rows and columns as the retained layout.");
        }
    }

    public static void InfoBarWrappedContent()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var surface = driver.CreateRenderTarget(240, 180);
        var panel = new UiNode { RootServices = app.UI.Services, Layout = UiLayoutSpec.Fill() };
        var notice = panel.Add(new UiInfoBarNode
        {
            Font = font, Text = "甲乙丙丁戊己", FillColor = Color.Transparent, DrawBorder = false, AccentColor = Color.Transparent,
            Layout = new() { AnchorMax = new(.5f, 0), Margin = new(10, 7, 10, 0) }
        });
        notice.DismissButton.Visible = true;
        var root = new UiRoot(panel);
        root.UpdateViewport(surface.Width, surface.Height);
        var message = (UiLabelNode)notice.Children[0];
        var arranged = message.GetAbsoluteBounds();
        var expected = font.LayoutText(notice.Text, 85, lineSpacing: font.LayoutHeight + message.LineSpacing);
        var dismiss = notice.DismissButton.GetAbsoluteBounds();
        if (notice.Bounds.Width != 100 || expected.Lines.Count != 2 || arranged.Height != expected.Height ||
            dismiss.Top != arranged.Bottom + 6 || notice.GetAbsoluteBounds().Bottom != dismiss.Bottom + 6)
            throw new Exception("The notice reserves the height of the displayed rows and places the dismiss button below them.");

        var graphics = surface.GetGraphics(app.Render);
        try
        {
            graphics.Clear(Color.Transparent);
            graphics.SetColor(Color.White);
            graphics.DrawText(expected, arranged.Left, arranged.Top);
            var messagePixels = driver.ReadArgb(surface).Take((int)arranged.Bottom * surface.Width).ToArray();
            graphics.Clear(Color.Transparent);
            root.Draw(graphics);
            if (!messagePixels.Any(pixel => pixel != 0) || !messagePixels.SequenceEqual(driver.ReadArgb(surface).Take(messagePixels.Length)))
                throw new Exception("The status message paints the measured rows above its dismiss button.");
        }
        finally { graphics.PrepareForReuse(); }
    }

    public static void StackPanelTextConstraints()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var surface = driver.CreateRenderTarget(208, 208);
        var graphics = surface.GetGraphics(app.Render);
        const string text = "甲乙丙丁戊己";
        const float contentExtent = 54;

        try
        {
            var vertical = CreatePanel(UiOrientation.Vertical);
            var rowText = vertical.Add(new UiLabelNode { Layout = new(), Font = font, Text = text, Wrapping = UiTextWrapping.Wrap });
            var below = vertical.Add(new UiNode { Layout = UiLayoutSpec.Size(10, 10) });
            var root = Arrange(vertical);
            var horizontalLayout = font.LayoutText(text, contentExtent, lineSpacing: font.LayoutHeight + rowText.LineSpacing);
            if (rowText.Bounds.Width != contentExtent || horizontalLayout.Lines.Count != 3 ||
                rowText.DesiredSize.Height != horizontalLayout.Height || below.Bounds.Top != rowText.Bounds.Bottom + vertical.Spacing)
                throw new Exception("The stack measures wrapped rows within its padded width and leaves space for each one.");
            var rows = rowText.GetAbsoluteBounds();
            ComparePixels(root, () => graphics.DrawText(horizontalLayout, rows.X, rows.Y));

            var horizontal = CreatePanel(UiOrientation.Horizontal);
            var columnText = horizontal.Add(new UiLabelNode { Layout = new(), Font = font, Text = text, VerticalColumns = VerticalColumnOrder.RightToLeft });
            var right = horizontal.Add(new UiNode { Layout = UiLayoutSpec.Size(10, 10) });
            root = Arrange(horizontal);
            var verticalLayout = font.LayoutVerticalText(text, contentExtent);
            if (columnText.Bounds.Height != contentExtent || columnText.DesiredSize.Width != verticalLayout.Width ||
                right.Bounds.Left != columnText.Bounds.Right + horizontal.Spacing)
                throw new Exception("The stack measures columns within its padded height and leaves space for each one.");
            var columns = columnText.GetAbsoluteBounds();
            ComparePixels(root, () => font.DrawVertical(graphics, verticalLayout, columns.X,
                columns.Y + (columns.Height - verticalLayout.Height) / 2, Color.White));
        }
        finally { graphics.PrepareForReuse(); }

        UiStackPanelNode CreatePanel(UiOrientation orientation)
        {
            bool vertical = orientation == UiOrientation.Vertical;
            return new()
            {
                Orientation = orientation, Spacing = 5,
                Padding = vertical ? new(19, 5, 23, 7) : new(5, 19, 7, 23),
                HorizontalContentAlignment = vertical ? UiHorizontalAlignment.Stretch : UiHorizontalAlignment.Left,
                VerticalContentAlignment = vertical ? UiVerticalAlignment.Top : UiVerticalAlignment.Stretch,
                Layout = new()
                {
                    AnchorMin = vertical ? new(.25f, 0) : new(0, .25f),
                    AnchorMax = vertical ? new(.75f, 0) : new(0, .75f),
                    Margin = vertical ? new(4, 3, 4, 0) : new(3, 4, 0, 4)
                }
            };
        }

        UiRoot Arrange(UiStackPanelNode stack)
        {
            var panel = new UiNode { Layout = UiLayoutSpec.Fill(), RootServices = app.UI.Services };
            panel.Add(stack);
            var root = new UiRoot(panel);
            root.UpdateViewport(surface.Width, surface.Height);
            return root;
        }

        void ComparePixels(UiRoot root, Action drawReference)
        {
            graphics.Clear(Color.Transparent);
            graphics.SetColor(Color.White);
            drawReference();
            var expected = driver.ReadArgb(surface);
            graphics.Clear(Color.Transparent);
            root.Draw(graphics);
            if (!expected.Any(pixel => pixel != 0) || !expected.SequenceEqual(driver.ReadArgb(surface)))
                throw new Exception("A stack paints the rows or columns reserved by measurement.");
        }
    }

    public static void AnchoredFlowTextConstraints()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var surface = driver.CreateRenderTarget(208, 220);
        var graphics = surface.GetGraphics(app.Render);
        try
        {
            CheckFlow(new UiGridPanelNode { Columns = 2 });
            CheckFlow(new UiWrapPanelNode());
        }
        finally { graphics.PrepareForReuse(); }

        void CheckFlow(UiFlowPanelNode flow)
        {
            flow.Layout = new() { AnchorMin = new(.25f, 0), AnchorMax = new(.75f, 0) };
            flow.Padding = new(8, 4);
            flow.ColumnSpacing = 6;
            flow.RowSpacing = 3;
            var labels = new[] { "甲乙丙丁戊己庚辛", "甲乙丙丁戊己" }
                .Select(text => flow.Add(new UiLabelNode { Layout = new(), Font = font, Text = text, Wrapping = UiTextWrapping.Wrap }))
                .ToArray();
            flow.Add(new UiNode { Layout = UiLayoutSpec.Size(38, 12) });
            var panel = new UiNode { RootServices = app.UI.Services, Layout = UiLayoutSpec.Fill() };
            panel.Add(flow);
            var root = new UiRoot(panel);
            root.UpdateViewport(surface.Width, surface.Height);
            float contentBottom = flow.Children.Max(x => x.Bounds.Bottom) + flow.Padding.Bottom;
            if (flow.Bounds.Width != surface.Width / 2 || flow.DesiredSize.Width != flow.Bounds.Width ||
                flow.Bounds.Height != contentBottom || flow.DesiredSize.Height != contentBottom)
                throw new Exception("The anchored panel reserves the full height of its arranged rows.");

            graphics.Clear(Color.Transparent);
            graphics.SetColor(Color.White);
            foreach (var label in labels)
            {
                var layout = font.LayoutText(label.Text, label.Bounds.Width, lineSpacing: font.LayoutHeight + label.LineSpacing);
                if (layout.Lines.Count <= 1 || layout.Height != label.Bounds.Height)
                    throw new Exception("Each text cell reserves the height of its rendered lines.");
                var bounds = label.GetAbsoluteBounds();
                graphics.DrawText(layout, bounds.X, bounds.Y);
            }
            var expected = driver.ReadArgb(surface);
            graphics.Clear(Color.Transparent);
            root.Draw(graphics);
            if (!expected.Any(pixel => pixel != 0) || !expected.SequenceEqual(driver.ReadArgb(surface)))
                throw new Exception("Flow layout measurement agrees with the drawn text cells.");
        }
    }

    public static void SplitPaneTextConstraints()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var surface = driver.CreateRenderTarget(208, 160);
        var panel = new UiNode { Layout = UiLayoutSpec.Fill(), RootServices = app.UI.Services };
        var split = panel.Add(new UiSplitViewNode
        {
            Layout = new() { AnchorMin = new(.25f, 0), AnchorMax = new(.75f, 1) }
        });
        var label = split.FirstPane.Add(new UiLabelNode
        {
            Layout = new() { AnchorMax = new(1, 0) }, Font = font, Text = "甲", Wrapping = UiTextWrapping.Wrap
        });
        var root = new UiRoot(panel);
        root.UpdateViewport(surface.Width, surface.Height);
        label.Text = "甲乙丙丁戊己";
        root.UpdateViewport(surface.Width, surface.Height);
        var expected = font.LayoutText(label.Text, 48, lineSpacing: font.LayoutHeight + label.LineSpacing);
        CheckHeight("Updating the text");

        var allocated = split.Bounds;
        split.Measure(new(400, surface.Height));
        split.Arrange(allocated);
        CheckHeight("Arranging the pane after a wider size probe");

        var graphics = surface.GetGraphics(app.Render);
        try
        {
            UiRect bounds = label.GetAbsoluteBounds();
            graphics.Clear(Color.Transparent);
            graphics.SetColor(Color.White);
            graphics.DrawText(expected, bounds.X, bounds.Y);
            var expectedInk = CopyPanePixels(bounds);
            graphics.Clear(Color.Transparent);
            root.Draw(graphics);
            if (!expectedInk.Any(pixel => pixel != 0) || !expectedInk.SequenceEqual(CopyPanePixels(bounds)))
                throw new Exception("The split pane draws the measured rows at its allocated width.");
        }
        finally { graphics.PrepareForReuse(); }

        void CheckHeight(string operation)
        {
            if (expected.Lines.Count != 3 || label.Bounds.Width != 48 ||
                label.DesiredSize.Height != expected.Height || label.Bounds.Height != expected.Height)
                throw new Exception($"{operation} must restore measurements for the allocated pane width.");
        }

        int[] CopyPanePixels(UiRect bounds)
        {
            var pixels = new List<int>();
            var readback = driver.ReadArgb(surface);
            for (int y = (int)bounds.Top; y < (int)bounds.Bottom; y++)
            for (int x = (int)bounds.Left; x < (int)bounds.Right; x++)
                pixels.Add(readback[y * surface.Width + x]);
            return pixels.ToArray();
        }
    }

    public static void WidgetDrawing()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var font = app.Fonts.Create(18);
        using var surface = driver.CreateRenderTarget(240, 100);
        var g = surface.GetGraphics(app.Render);
        var node = new TextNode();
        try
        {
            const float origin = 12, baseline = 36;
            using var custom = new DirectionalFont { Height = 10 };
            var customLine = custom.LayoutText("אב");
            if (customLine.Width != 18 || customLine.GetCaretPosition(new(0)).X != 18 || customLine.HitTestCaret(0, 0).Offset != 2)
                throw new Exception("Custom directional measurements, source cells and carets must share the same run.");
            foreach (int scale in new[] { 1, 2 })
            {
                node.ScaleX = node.ScaleY = scale;
                g.Clear(Color.Transparent);
                node.Paint(g, custom, "אב", 4, 8, false);
                if (driver.ReadArgb(surface).Count(pixel => pixel != 0) != 18 * scale * scale)
                    throw new Exception("Custom drawing must receive the resolved direction even when scaled.");
            }
            node.ScaleX = node.ScaleY = 1;
            foreach (var (composed, decomposed) in new[] { ("é", "e\u0301"), ("Ç", "C\u0327"), ("が", "か\u3099"),
                ("각", "각"), ("Å", "A\u030a"), ("й", "и\u0306") })
            {
                var a = font.LayoutText(composed);
                var b = font.LayoutText(decomposed);
                g.SetColor(Color.White);
                g.Clear(Color.Transparent);
                g.DrawText(a, origin, 4);
                var ink = driver.ReadArgb(surface);
                g.Clear(Color.Transparent);
                g.DrawText(b, origin, 4);
                if (a.Width != b.Width || !ink.SequenceEqual(driver.ReadArgb(surface)) || b.HitTestCaret(b.Width, 0).Offset != decomposed.Length ||
                    !a.Selection(0, composed.Length).SequenceEqual(b.Selection(0, decomposed.Length)))
                    throw new Exception($"Canonical forms of {composed} must share pixels and metrics while retaining source offsets.");
                var verticalA = font.LayoutVerticalText(composed);
                var verticalB = font.LayoutVerticalText(decomposed);
                if (verticalA.Height != verticalB.Height || !verticalA.Selection(0, composed.Length).SequenceEqual(verticalB.Selection(0, decomposed.Length)))
                    throw new Exception("Canonical forms disagree in vertical layout for " + composed);
            }
            foreach (string prefix in new[] { "1", "A", "א", "(", "甲" })
            foreach (string body in new[] { "\u200f", "a\u0301", "\u2067אב\u2069", "👩‍💻", "\t", "\r\n" })
            foreach (string suffix in new[] { "A", "ב", "2)" })
            {
                string text = prefix + body + suffix;
                var layout = font.LayoutText(text);
                g.SetColor(Color.White);
                g.Clear(Color.Transparent);
                g.DrawText(layout, origin, baseline - layout.Lines[0].Baseline);
                var expected = driver.ReadArgb(surface);
                if (!expected.Any(pixel => pixel != 0)) throw new Exception("Missing reference ink for " + text);
                foreach (bool centered in new[] { false, true })
                {
                    g.Clear(Color.Transparent);
                    node.Paint(g, font, text, centered ? origin + layout.Width / 2 : origin, baseline, centered);
                    if (!expected.SequenceEqual(driver.ReadArgb(surface)))
                        throw new Exception($"Widget ink differs from retained layout for {text} (centered={centered}).");
                }
            }
        }
        finally { g.PrepareForReuse(); }
    }
}
