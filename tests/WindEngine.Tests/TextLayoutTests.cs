using WindEngine.Resources.Loaders;
using WindEngine.Graphics.Drawing;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Resources;
using WindEngine.Text;
using WindEngine.Text.Vertical;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Bidi;
using WindEngine.Text.Layout;
using WindEngine.Text.Unicode;
using WindEngine.UI.Controls;
using WindEngine.UI.Styling;

internal static class TextLayoutTests
{
    public static void BundledDictionaries()
    {
        int bundleReads = 0;
        using var resources = new ResourceManager(path =>
        {
            if (path.EndsWith(".bundle", StringComparison.Ordinal)) bundleReads++;
            return TestApp.OpenAssets?.Invoke(path) ?? File.OpenRead(Path.Combine(AppContext.BaseDirectory, path));
        });
        resources.Register(new BinaryResourceLoader());
        resources.Register(new FontAssetLoader());
        var engine = resources.MountAssetCatalog("engine", "engine.catalog");
        string fontBundle = engine.GetBlobBundleFile(nameof(EngineResources.NotoSansCjk));
        foreach (string name in new[] { nameof(EngineResources.Unicode18), nameof(EngineResources.ThaiDictionary), nameof(EngineResources.BurmeseDictionary) })
        {
            var asset = engine.Catalog.Resources.Single(asset => asset.Id == name);
            if (engine.GetBlobBundleFile(name) != fontBundle || asset.Location is not { Zstd: true })
                throw new Exception($"Expected {name} to be compressed in the default font bundle.");
        }

        var breaks = new DictionaryLineBreaks(new EngineResources(resources));
        _ = breaks.Opportunities("Latin text");
        if (bundleReads != 0) throw new Exception("Text without dictionary breaks opened the dictionary bundle.");
        const string thai = "ภาษาไทย", burmese = "မြန်မာနိုင်ငံဘာသာစကား";
        if (!breaks.Opportunities(thai)["ภาษา".Length] || bundleReads != 1)
            throw new Exception("First Thai segmentation should read only the Thai dictionary.");
        if (!breaks.Opportunities(thai)["ภาษา".Length] || bundleReads != 1)
            throw new Exception("Thai segmentation should reuse the parsed dictionary.");
        if (!breaks.Opportunities(burmese)["မြန်မာနိုင်ငံ".Length] || bundleReads != 2)
            throw new Exception("First Burmese segmentation should read only the Burmese dictionary.");
    }

    public static void InvisibleGraphemeStops()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var font = app.Fonts.Create(20);
        Check("\u200b\u2060", "", rtl: false);
        Check("A\u200b\u2060B", "AB", rtl: false);
        Check("A\u00ad\u00adB", "AB", rtl: false);
        Check("א\u200b\u2060ב", "אב", rtl: true);

        var markdown = new UiMarkdownLayout(new("A\u200b\u2060B"), new UiMarkdownStyle { Font = font }, 160, _ => null);
        var run = markdown.Runs.Single();
        if (run.Prepared.HitMap.Move(1, 1) != 2 || run.Prepared.HitMap.Move(2, 1) != 3)
            throw new Exception("Markdown must preserve invisible source offsets in its retained run.");

        var blankColumn = font.LayoutVerticalText("甲\n\u200b\u2060");
        float blankX = blankColumn.GetCaretPosition(new(2)).X;
        if (blankColumn.HitTestCaret(blankX, -1).Offset != 2 || blankColumn.HitTestCaret(blankX, 50).Offset != 4 ||
            blankColumn.GetCaretPosition(new(4)).Y != 0 || blankColumn.Selection(2, 4).Any(rect => rect.Height != 0))
            throw new Exception("A column of invisible graphemes must retain both source edges.");

        var sideways = font.LayoutVerticalText("\u200bA\u2060");
        float columnX = sideways.GetCaretPosition(new(0)).X;
        if (sideways.Height != font.LayoutVerticalText("A").Height || sideways.HitTestCaret(columnX, -1).Offset != 0 ||
            sideways.HitTestCaret(columnX, sideways.Height + 1).Offset != 3)
            throw new Exception("Sideways text must retain invisible offsets at both visual edges.");

        var sidewaysRtl = font.LayoutVerticalText("\u200bא\u2060");
        columnX = sidewaysRtl.GetCaretPosition(new(0)).X;
        if (sidewaysRtl.HitTestCaret(columnX, -1).Offset != 3 ||
            sidewaysRtl.HitTestCaret(columnX, sidewaysRtl.Height + 1).Offset != 0)
            throw new Exception("Sideways right-to-left text must retain the reversed invisible edges.");

        void Check(string text, string visible, bool rtl)
        {
            var layout = font.LayoutText(rtl ? TextParagraphDirection.RightToLeft : TextParagraphDirection.LeftToRight, text);
            if (layout.Width != font.MeasureTextWidth(visible))
                throw new Exception("Invisible graphemes must leave the same display width.");
            var map = layout.Lines.Single().HitMap;
            foreach (int direction in new[] { -1, 1 })
            {
                int advance = rtl ? -direction : direction;
                int start = advance < 0 ? text.Length : 0;
                TextCaret caret = new(start);
                for (int step = 1; step <= text.Length; step++)
                {
                    caret = map.MoveCaret(caret, direction);
                    if (caret.Offset != start + step * advance)
                        throw new Exception($"Caret moved to {caret.Offset} instead of {start + step * advance} in {text}.");
                }
            }
            int hidden = visible.Length == 0 ? 0 : 1;
            float x = layout.GetCaretPosition(new(hidden)).X;
            if (layout.GetCaretPosition(new(hidden + 1)).X != x || layout.GetCaretPosition(new(hidden + 2)).X != x ||
                layout.Selection(hidden, hidden + 2).Any(rect => rect.Width != 0))
                throw new Exception("Invisible source offsets must share a position and have no selection ink.");
        }
    }

    public static void InvisibleStopsInsideLigatures()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var fixture = FontFixture.Open("UprightCaretFixture.ttf");
        using var bytes = new MemoryStream();
        fixture.CopyTo(bytes);
        var face = data.Sources.LoadFace(bytes.ToArray());
        using var font = new TrueTypeFont(40, 0, new FontStyleDefinition { Font = "Invisible ligature carets" }, data, _ => face);
        using var image = driver.CreateRenderTarget(80, 135);
        var graphics = image.GetGraphics(app.Render);
        var cases = new[] { ("a\u200bb", "ab"), ("一\u200b二三", "一二三"), ("一\u2060二三", "一二三") };
        try
        {
            graphics.SetColor(Color.White);
            foreach (var (text, visible) in cases)
            foreach (int tracking in new[] { 0, 2 })
            {
                font.AdvanceReduction = tracking;
                var horizontal = font.LayoutText(text);
                var plain = font.LayoutText(visible);
                Check(horizontal.Lines.Single().HitMap, plain.Lines.Single().HitMap, horizontal.Width, plain.Width);
                var vertical = font.LayoutVerticalText(text);
                var plainVertical = font.LayoutVerticalText(visible);
                Check(vertical.Layers[0].Lines.Single().Map, plainVertical.Layers[0].Lines.Single().Map, vertical.Height, plainVertical.Height);
                graphics.Clear(Color.Transparent);
                graphics.DrawText(plainVertical, 4, 4);
                var ink = driver.ReadArgb(image);
                graphics.Clear(Color.Transparent);
                graphics.DrawText(vertical, 4, 4);
                if (!ink.Any(pixel => pixel != 0) || !ink.SequenceEqual(driver.ReadArgb(image)))
                    throw new Exception("A hidden character inside the vertical ligature must leave the same rendered ink.");
            }
        }
        finally { graphics.PrepareForReuse(); }

        static void Check(TextHitMap map, TextHitMap plain, float advance, float plainAdvance)
        {
            float edge = plain.CaretX(1);
            if (MathF.Abs(advance - plainAdvance) > .001f || MathF.Abs(map.CaretX(1) - edge) > .001f ||
                MathF.Abs(map.CaretX(2) - edge) > .001f || map.Selection(1, 2).Any(selection => selection.Right > selection.Left))
                throw new Exception($"The invisible grapheme inside a ligature should have a zero-width selection at {edge}. " +
                    $"Got {map.CaretX(1)} to {map.CaretX(2)} with advance {advance}, expected {plainAdvance}.");
            var before = map.MoveCaret(new(0), 1);
            var after = map.MoveCaret(before, 1);
            if (before.Offset != 1 || after.Offset != 2 || map.MoveCaret(after, -1) != before)
                throw new Exception("Both source edges of an invisible grapheme inside a ligature must remain editable.");
        }
    }

    public static void SharedLayout()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var font = app.Fonts.Create(20);
        void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
        const string neutral = "12 !";
        var auto = font.LayoutText(neutral);
        var rtlNumbers = font.LayoutText(TextParagraphDirection.RightToLeft, neutral);
        Check(!auto.Lines[0].RightToLeft && rtlNumbers.Lines[0].RightToLeft &&
            rtlNumbers.HitTestCaret(0, 0).Offset == neutral.Length && auto.HitTestCaret(0, 0).Offset == 0 &&
            font.ParagraphDirection == TextParagraphDirection.Auto, "Per-layout paragraph direction on numbers and punctuation.");
        font.ParagraphDirection = TextParagraphDirection.RightToLeft;
        Check(font.LayoutText(neutral).GetCaretPosition(new(0)) == rtlNumbers.GetCaretPosition(new(0)) &&
            font.GetTextHitMap(neutral).HitTest(0) == neutral.Length &&
            font.LayoutText("12\r\n\r\n").Lines.All(l => l.RightToLeft), "Empty rows and ordinary font entry points inherit the base direction.");
        var numericLabel = new UiLabelNode { Font = font, Text = neutral };
        var rtlLabel = numericLabel.BuildLayout(120);
        var bounds = new Rect(0, 0, 120, 60);
        Check(rtlLabel.Lines[0].RightToLeft && font.GetWordWrappedSubStrings(neutral, bounds).Layout.Lines[0].RightToLeft,
            "Label and wrapped font API inherit the RTL paragraph.");
        font.ParagraphDirection = TextParagraphDirection.LeftToRight;
        Check(!numericLabel.BuildLayout(120).Lines[0].RightToLeft && rtlLabel.Lines[0].RightToLeft &&
            !font.GetWordWrappedSubStrings(neutral, bounds).Layout.Lines[0].RightToLeft,
            "Changing the direction invalidates widget caches while retained layouts keep their original direction.");
        font.ParagraphDirection = TextParagraphDirection.Auto;
        float interval = 4 * font.MeasureTextWidth(" ");
        foreach (string beforeTab in new[] { "i", "AAAA", "i\t" })
        {
            string value = beforeTab + "\tB";
            float before = font.MeasureTextWidth(beforeTab);
            float stop = (MathF.Floor(before / interval) + 1) * interval;
            var map = font.GetTextHitMap(value);
            var tab = map.Cells.Single(c => c.Start == beforeTab.Length);
            Check(Math.Abs(tab.Right - stop) < .01f && map.HitTest(tab.Right - .01f) == beforeTab.Length + 1
                && Math.Abs(font.LayoutText(value).Width - (stop + font.MeasureTextWidth("B"))) < .01f, "Tab stop and hit area.");
        }
        Check(app.Fonts.LoadedDefaultFontCount == 1, "Tabs use the primary space advance without loading fallback faces.");
        foreach (var (value, direction) in new[]
        {
            ("\u200e\u200e", TextParagraphDirection.LeftToRight),
            ("\u200f\u200f", TextParagraphDirection.RightToLeft),
            ("\u200eA\u200e", TextParagraphDirection.LeftToRight),
            ("\u200fא\u200f", TextParagraphDirection.RightToLeft)
        })
        {
            var line = font.LayoutText(direction, value).Lines.Single();
            int left = direction == TextParagraphDirection.LeftToRight ? 0 : value.Length;
            int right = value.Length - left;
            Check(line.HitMap.HitTest(-10) == left && line.HitMap.HitTest(line.Width + 10) == right,
                $"The hit map must include zero-width controls at the visual edges of {direction} text.");
            Check(line.HitMap.CaretX(left) == 0 && Math.Abs(line.HitMap.CaretX(right) - line.Width) < .01f &&
                line.HitMap.Selection(0, 1).Count() == 0 && line.HitMap.Selection(value.Length - 1, value.Length).Count() == 0,
                "Invisible directional controls contribute caret stops without adding selection ink.");
        }
        const string discretionary = "co\u00adoperate";
        float hyphenatedWidth = font.MeasureTextWidth("co-");
        var hyphenated = font.LayoutText(discretionary, hyphenatedWidth + .01f).Lines;
        Check(hyphenated[0].Text == "co-" && hyphenated[0].Fragments.Single().Text == "co-" &&
            hyphenated[1].Start == 3 && Math.Abs(hyphenated[0].Width - hyphenatedWidth) < .01f,
            "A chosen soft hyphen paints a measured hyphen at the original offset.");
        Check(font.LayoutText(discretionary, hyphenatedWidth - .1f).Lines.All(l => l.Width <= hyphenatedWidth - .1f) &&
            Math.Abs(font.MeasureTextWidth(discretionary) - font.MeasureTextWidth("cooperate")) < .01f,
            "Only chosen, fitting soft hyphens have an advance.");
        var hidden = font.GetTextHitMap(discretionary);
        Check(Math.Abs(hidden.CaretX(2) - hidden.CaretX(3)) < .01f, "An unused soft hyphen has two coincident caret stops.");
        var hyphenDoc = new UiMarkdownDocument(discretionary);
        var hyphenFlow = new UiMarkdownLayout(hyphenDoc, new UiMarkdownStyle { Font = font }, hyphenatedWidth + .01f, _ => null);
        Check(hyphenFlow.Runs[0].ShapedText == "co-" && hyphenDoc.PlainText == discretionary,
            "Markdown draws the selected hyphen and keeps original clipboard text.");
        string mixedTabs = "אב\tABC\tג";
        Check(Math.Abs(font.GetTextHitMap(mixedTabs).Cells.Max(c => c.Right) - font.LayoutText(mixedTabs).Width) < .01f,
            "RTL tab positions use the same visual line origin during measuring and shaping.");
        foreach (string delimiter in new[] { "\n", "\r", "\r\n", "\u2028" })
        {
            var lines = font.LayoutText("A" + delimiter + delimiter + "A" + delimiter).Lines;
            Check(lines.Count == 4 && lines[1].Text == "" && lines[3].Text == "", "Explicit empty lines must survive.");
            Check(lines[2].Start == 1 + 2 * delimiter.Length, "Offsets must refer to unnormalized input.");
            Check(font.StringHeight("A" + delimiter + "A") > font.StringHeight("A"), "Multiline block height.");
            var hard = font.LayoutText("A" + delimiter + delimiter + "A");
            var markers = hard.Selection(1, 1 + 2 * delimiter.Length).ToArray();
            Check(markers.Length == 2 && markers[0].X == hard.Lines[0].Width && markers[1].X == 0 &&
                markers[0].Width > 0 && markers[1].Y == hard.Lines[1].Top, "Selected separators mark the preceding row, including an empty row.");
            var vertical = font.LayoutVerticalText("甲" + delimiter + delimiter + "乙");
            var columnMarks = vertical.Selection(1, 1 + 2 * delimiter.Length).ToArray();
            Check(columnMarks.Length == 2 && columnMarks[0].X != columnMarks[1].X && columnMarks[0].Height > 0 &&
                columnMarks[1].Y == 0, "Hard separators have a selection marker in vertical columns.");
        }
        var rtlBreak = font.LayoutText(TextParagraphDirection.RightToLeft, "12\n");
        var rtlMark = rtlBreak.Selection(2, 3).Single();
        Check(rtlMark.X + rtlMark.Width == 0, "The break marker follows the paragraph's visual end.");
        const string mixedBeforeBreak = "Aאב";
        var beforeBreak = new TextCaret(mixedBeforeBreak.Length, TextAffinity.Upstream);
        foreach (string delimiter in new[] { "\n", "\r\n", "\u2028" })
        {
            string source = mixedBeforeBreak + delimiter + "乙";
            int afterBreak = mixedBeforeBreak.Length + delimiter.Length;
            var mixedRows = font.LayoutText(source);
            var horizontalMarker = mixedRows.Selection(beforeBreak.Offset, afterBreak).Single();
            Check(mixedRows.HitTestCaret((float)(horizontalMarker.X + horizontalMarker.Width / 2), (float)horizontalMarker.Y) == beforeBreak,
                "The selected horizontal break must hit its source boundary after an RTL run.");

            foreach (var order in new[] { VerticalColumnOrder.LeftToRight, VerticalColumnOrder.RightToLeft })
            {
                var mixedColumns = font.LayoutVerticalText(source, order: order);
                var verticalMarker = mixedColumns.Selection(beforeBreak.Offset, afterBreak).Single();
                Check(mixedColumns.HitTestCaret((float)(verticalMarker.X + verticalMarker.Width / 2),
                    (float)(verticalMarker.Y + verticalMarker.Height / 2)) == beforeBreak,
                    "The selected vertical break must hit its source boundary after a sideways RTL run.");
            }
        }
        foreach (var (first, second) in new[] { ("ภาษา", "ไทย"), ("မြန်မာနိုင်ငံ", "ဘာသာစကား") })
        {
            string sentence = first + second;
            float available = font.MeasureTextWidth(first + second[..UnicodeBreaks.GraphemeLength(second)]);
            var rows = font.LayoutText(sentence, available);
            Check(rows.Lines.First().Text == first && string.Concat(rows.Lines.Select(x => x.Text)) == sentence,
                $"Dictionary word wrapping failed for {sentence}.");
            var boundaries = font.DictionaryBreaks.Opportunities(sentence);
            Check(boundaries[first.Length] && UnicodeBreaks.Elements(sentence).All(e =>
                !Enumerable.Range(e.Start + 1, e.Length - 1).Any(i => boundaries[i])), "Word boundary split a grapheme.");
        }
        string paragraph = "中文标点，和中文标点。";
        int width = font.StringWidth("中文标点");
        var layout = font.LayoutText(paragraph, width);
        Check(layout.Lines.Count > 1 && layout.Lines.All(row => !row.Text.StartsWith('，') && !row.Text.StartsWith('。')), "CJK punctuation.");
        Check(font.GetWordWrappedSubStrings(paragraph, new Rect(0, 0, width, 10)).Strings.SequenceEqual(layout.Lines.Select(row => row.Text)), "Legacy wrapping must agree.");
        using var surface = driver.CreateRenderTarget(200, 100);
        var g = surface.GetGraphics(app.Render);
        g.SetFont(font);
        int maxWidth = 0, tail = 0, breaks = 0;
        g.WriteWordWrapped(new(0, 0, width, 100), "^FF0000^" + paragraph, -1, -1, ref maxWidth, -1, ref tail, ref breaks, false);
        Check(breaks + 1 == layout.Lines.Count && maxWidth == (int)Math.Ceiling(layout.Width), "Color tags and DrawingContext metrics.");
        // The continuation begins with digits. Its directional context comes from the Hebrew paragraph.
        int continuationWidth = font.StringWidth("123 + ABC") + 1;
        string prefix = "א";
        while (font.StringWidth(prefix + "א ") <= continuationWidth) prefix += "א";
        string mixed = prefix + " 123 + ABC";
        var continuation = font.LayoutText(mixed, continuationWidth).Lines.Last();
        Check(continuation.Text == "123 + ABC" && continuation.Fragments[0].Text == "ABC"
            && continuation.Fragments[^1].Text == "123", "Expected the RTL continuation as ABC, separator, 123. Got " + continuation.Text + " [" + string.Join("|", continuation.Fragments.Select(f => f.Text)) + "]");
        var clippedRtl = font.LayoutText(mixed + " MORE WORDS", continuationWidth, maxLines: 2, trimming: TextTrimming.Ellipsis).Lines[1];
        Check(clippedRtl.Text.StartsWith("123", StringComparison.Ordinal) && clippedRtl.Text.EndsWith('…')
            && clippedRtl.Fragments[0].Text.Contains('…') && clippedRtl.Fragments[^1].Text == "123"
            && clippedRtl.Width <= continuationWidth, "The ellipsis on a wrapped RTL continuation belongs on the visual left.");
        using var scaled = app.Fonts.Create(24);
        foreach (string empty in new[] { string.Empty, null })
        {
            var zero = scaled.LayoutText(empty);
            Check(zero.Lines.Count == 0 && zero.Height == 0 && zero.Width == 0 && scaled.MeasureString(empty).Y == 0
                && scaled.StringHeight(empty) == 0 && scaled.GetWordWrappedSubStrings(empty, new(0, 0, 100, 80)).Layout.Height == 0
                && zero.GetCaretPosition(default).Y == 0 && !zero.Selection(0, 1).Any(),
                "Empty text has zero extents in every non-editable block API.");
        }
        var emptyEditor = ParagraphComposer.Layout(scaled, "", 60, true, int.MaxValue, TextAlignment.Left,
            TextTrimming.None, scaled.LayoutHeight, editable: true);
        Check(emptyEditor.Lines.Count == 1 && emptyEditor.Height == scaled.LayoutHeight
            && scaled.LayoutText("\r\n").Lines.Count == 2, "Editors and explicit empty lines retain their line boxes.");
        var naturalMap = scaled.LayoutText("אב A\t甲").Lines[0].HitMap;
        Check(ReferenceEquals(naturalMap, scaled.GetTextHitMap("אב A\t甲")), "Natural-width hit testing must reuse the retained line.");
        var rtlTabs = scaled.GetWordWrappedSubStrings("אב 12\tA ב 234\tAB", new Rect(0, 0, 49, 100));
        int tabRow = Array.IndexOf(rtlTabs.Strings, "12\tA");
        Check(tabRow >= 0 && rtlTabs.StringDimensions[tabRow].X == rtlTabs.Layout.Lines[tabRow].Width
            && rtlTabs.StringDimensions[tabRow].X <= 49 && scaled.StringWidth(rtlTabs.Strings[tabRow]) > 49,
            "Cached continuation dimensions must keep the paragraph's directional tab stops.");
        scaled.ScaleY = 2;
        var twoLines = scaled.LayoutText("甲\n乙");
        Check(Math.Abs(twoLines.Height - scaled.StringHeight("甲\n乙")) < 1f
            && twoLines.Lines[1].Baseline - twoLines.Lines[0].Baseline >= scaled.GetHeight() * 1.9f,
            "Scaled line boxes and baselines must follow the measured text.");
        g.SetFont(scaled);
        foreach (float scale in new[] { 1f, 1.375f, 2f })
        {
            scaled.ScaleY = scale;
            g.Clear(Color.Transparent);
            g.DrawString("甲", 10, 60);
            var direct = driver.ReadArgb(surface);
            g.Clear(Color.Transparent);
            var saved = scaled.LayoutText("甲", 190);
            int measuredWidth = 0;
            int measuredHeight = g.GetWordWrappedHeight(190, "甲", -1, ref measuredWidth);
            g.DrawStringWordWrapped("甲", 10, 60, 190);
            Check(direct.Any(p => p != 0) && direct.SequenceEqual(driver.ReadArgb(surface))
                && measuredHeight == (int)Math.Ceiling(saved.Height) && measuredWidth == (int)Math.Ceiling(saved.Width)
                && ReferenceEquals(saved, scaled.LayoutText("甲", 190)), "Wrapped graphics must use the retained baseline and row metrics.");
        }
        g.SetFont(font);
        foreach (int scalar in new[] { 0x034f, 0x200b, 0x2060, 0xfeff, 0x2028, 0x2029, 0x85 })
        {
            var rune = new System.Text.Rune(scalar);
            Check(font.RuneWidth(rune) == 0 && font.RuneAdvance(rune, new System.Text.Rune('A')) == 0 &&
                font.LayoutText(rune.ToString()).Width == 0, $"U+{scalar:X} has an independent advance.");
        }
        Check(font.LayoutText("A\u034fB").Width == font.LayoutText("AB").Width, "CGJ introduced an extra glyph advance.");
        var splitRtl = new BidiText("אבגד").Line(0, 4, [2]);
        Check(splitRtl[0].Start == 2 && splitRtl[1].Start == 0, "Inline spans must follow visual order.");
        var markdown = new UiMarkdownDocument("אב**גד**");
        var flow = new UiMarkdownLayout(markdown, new UiMarkdownStyle { Font = font }, 160, _ => null);
        Check(flow.Runs.Count == 2 && flow.Runs[0].Text == "גד" && flow.Runs[1].Start == 0,
            "Markdown formatting must retain visual order and original source offsets.");
        foreach (string source in new[] { "ب**ب**", "ب[ب](#target)", "ل**ا**" })
        {
            var formatted = new UiMarkdownLayout(new(source), new UiMarkdownStyle { Font = font }, 300, _ => null);
            string plain = source.StartsWith('ل') ? "لا" : "بب";
            Check(formatted.Runs.Count == 2 && formatted.Runs.All(r => r.ShapedText == plain)
                && Math.Abs(formatted.Runs.Sum(r => r.Bounds.Width) - font.MeasureTextWidth(plain)) < 0.01f,
                "Inline shaping, link bounds and ligature caret geometry must share one glyph run.");
        }
        var label = new UiLabelNode { Font = font, Text = "设置  Settings  🚀" };
        var natural = label.BuildLayout(float.PositiveInfinity);
        var fixedWidth = label.BuildLayout(320);
        static void MeasureLabels(UiLabelNode node)
        {
            for (int i = 0; i < 1000; i++) { node.BuildLayout(float.PositiveInfinity); node.BuildLayout(320); }
        }
        // Warm the same loop used below, including the Wasm interpreter's trace compilation.
        for (int pass = 0; pass < 10; pass++) MeasureLabels(label);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        MeasureLabels(label);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Check(bytes == 0 && ReferenceEquals(fixedWidth, label.BuildLayout(320))
            && ReferenceEquals(natural, label.BuildLayout(float.PositiveInfinity)), $"Warm label layouts allocated {bytes} bytes.");
        font.ScaleX *= 2;
        Check(!ReferenceEquals(fixedWidth, label.BuildLayout(320)), "Rescaling a shared font must invalidate label layout.");
        font.ScaleX /= 2;
        var pixels = surface;
        scaled.LayoutCachingEnabled = false;
        scaled.ScaleY = 1;
        var retained = scaled.LayoutText("A\tאב👩‍💻\nxy", 155, alignment: TextAlignment.Center);
        g.SetColor(Color.White);
        g.Clear(Color.Transparent);
        g.DrawText(retained, 2, 2);
        int[] referencePixels = driver.ReadArgb(pixels);
        var mark = retained.Selection(9, 11).ToArray();
        var xy = retained.Lines[^1];
        var xyLeft = retained.GetCaretPosition(new(xy.Start));
        Check(retained.HitTestCaret(xyLeft.X + .1f, xy.Top).Offset == xy.Start &&
            retained.Selection(xy.Start, xy.Start + 1).Single().X == xyLeft.X,
            "Caret, hit testing and selection must use aligned original offsets.");
        scaled.ScaleX = 2;
        scaled.ScaleY = 2;
        scaled.AdvanceReduction = 4;
        scaled.Ascent += 9;
        scaled.EnableLayer(0, false);
        g.Clear(Color.Transparent);
        g.DrawText(retained, 2, 2);
        Check(referencePixels.Any(c => c != 0) && driver.ReadArgb(pixels).SequenceEqual(referencePixels)
            && retained.Selection(9, 11).SequenceEqual(mark), "Drawing or selecting a retained layout must not reshape it.");
        scaled.EnableLayer(0, true);
        scaled.Ascent -= 9;
        var controls = font.LayoutText("A\u2066\u2069B");
        Check(controls.GetCaretPosition(new(1)).X == controls.GetCaretPosition(new(2)).X &&
            controls.GetCaretPosition(new(2)).X == controls.GetCaretPosition(new(3)).X, "Hidden controls must retain their logical caret position.");
        var shortLine = font.LayoutText("ABCDEF", font.MeasureTextWidth("AB…"), false, 1, trimming: TextTrimming.Ellipsis);
        Check(shortLine.HitTestCaret(999, 0).Offset == 2 && !shortLine.Selection(2, 6).Any(),
            "The synthetic ellipsis must not introduce an editable source character.");
        // Exercise combinations as well as the fixed reproductions above.
        var random = new Random(24017);
        string[] pieces = ["AV", "甲", "אב", "لَا", "e\u0301", "\U00020000\u0301", "👩‍💻", "\t", "\u2066\u2069", "\n"];
        for (int sample = 0; sample < 32; sample++)
        {
            string mixedText = string.Concat(Enumerable.Range(0, 6).Select(_ => pieces[random.Next(pieces.Length)]));
            scaled.ScaleX = scaled.ScaleY = sample % 2 == 0 ? 1 : 1.5f;
            scaled.AdvanceReduction = sample % 3;
            var block = scaled.LayoutText(mixedText, 90, true, 3, (TextAlignment)(sample % 4), TextTrimming.Ellipsis);
            foreach (var row in block.Lines)
            {
                foreach (var cell in row.HitMap.Cells)
                {
                    var hit = block.HitTestCaret((cell.Left + cell.Right) / 2, row.Top);
                    Check(hit.Offset >= row.Start && hit.Offset <= row.Start + row.Length && cell.Right >= cell.Left &&
                        cell.Start >= 0 && cell.End <= row.Length && float.IsFinite(block.GetCaretPosition(hit).X),
                        $"Invalid shared geometry for mixed sample {sample}.");
                }
            }
            Check(block.Selection(0, mixedText.Length).All(box => box.Width >= 0 && box.Height > 0),
                $"Invalid selection rectangle for mixed sample {sample}.");
        }
        int[] DrawAlpha(string marked, bool wrapped = true, int lineWidth = 150)
        {
            g.Clear(Color.Transparent);
            g.SetColor(Color.White);
            int measured = 0, last = 0, count = 0;
            if (wrapped) g.WriteWordWrapped(new(0, 0, lineWidth, 80), marked, -1, -1, ref measured, -1, ref last, ref count, true);
            else g.DrawStringColor(marked, 0, font.GetAscent() - font.GetAscentPadding());
            return driver.ReadArgb(pixels).Select(pixel => (int)((uint)pixel >> 24)).ToArray();
        }
        int[] joined = DrawAlpha("بب");
        int firstRowPixels = pixels.Width * font.GetHeight();
        Check(DrawAlpha(discretionary, lineWidth: (int)Math.Ceiling(hyphenatedWidth)).Take(firstRowPixels)
            .SequenceEqual(DrawAlpha("co-", false).Take(firstRowPixels)) &&
            DrawAlpha(discretionary).SequenceEqual(DrawAlpha("cooperate")), "Discretionary hyphen pixels in wrapped and unbroken text.");
        Check(DrawAlpha("\t").All(a => a == 0) && DrawAlpha("i\tB").SequenceEqual(DrawAlpha("i\tB", false)),
            "Tabs advance without painting ink in direct and wrapped drawing.");
        Check(joined.Any(a => a > 0) && joined.SequenceEqual(DrawAlpha("ب^FF0000^ب")) && joined.SequenceEqual(DrawAlpha("ب^FF0000^ب", false)),
            "A color boundary must preserve Arabic joining and visual position.");
        var truncated = font.LayoutText("A👩‍👩‍👦BCD", font.StringWidth("A…"), false, 1, trimming: TextTrimming.Ellipsis);
        Check(truncated.Lines.Single().Text == "A…", "Ellipsis must fit without splitting an emoji.");
        Check(font.LayoutText("ABC", 0, false, 1, trimming: TextTrimming.Ellipsis).Lines[0].Text.Length == 0, "No room even for ellipsis.");
        using var fractional = app.Fonts.Create(19);
        foreach (string kept in new[] { "AB", "אבA", "i\tA", "e\u0301" })
        {
            string expectedText = kept + "…";
            float exact = fractional.LayoutText(expectedText).Width;
            string source = kept + "WIDE";
            var row = fractional.LayoutText(source, exact, false, 1, trimming: TextTrimming.Ellipsis).Lines.Single();
            Check(row.Text == expectedText && row.Length == kept.Length && Math.Abs(row.Width - exact) < .001f,
                $"An ellipsis at the exact shaped width should retain {kept}.");
            var narrow = fractional.LayoutText(source, exact - .01f, false, 1, trimming: TextTrimming.Ellipsis).Lines.Single();
            Check(narrow.Length < kept.Length && narrow.Width <= exact - .01f, "Ellipsis must fit the fractional space available.");
        }
        var justified = font.LayoutText("中文标题标题", width + 3, alignment: TextAlignment.Justify);
        Check(justified.Lines.Count > 1 && justified.Lines[0].Width == width + 3 &&
            justified.Lines[^1].Width == font.MeasureTextWidth(justified.Lines[^1].Text), "Justify only soft lines.");
        foreach (var (sentence, limit) in new[]
        {
            ("甲 אבג 中文乙丁戊己", 71f),
            ("אבג 中文乙丁戊己", font.MeasureTextWidth("אבג 中文") + 3)
        })
        {
            var block = font.LayoutText(sentence, limit, alignment: TextAlignment.Justify);
            var row = block.Lines[0];
            var last = row.Fragments[^1];
            var selection = block.Selection(0, row.Length).ToArray();
            float furthest = row.HitMap.Cells.Max(c => c.Right);
            Check(block.Lines.Count > 1 && Math.Abs(row.Width - limit) < .01f &&
                Math.Abs(last.X + last.Prepared.Width - limit) < .01f &&
                Math.Abs(furthest - limit) < .01f && Math.Abs(selection.Max(r => r.X + r.Width) - limit) < .01f,
                "Justification must spend its space once across the visual line, including at direction changes.");
            var rightEdge = block.HitTestCaret(limit, row.Top);
            Check(Math.Abs(block.GetCaretPosition(rightEdge).X - limit) < .01f,
                "The justified caret, selection, and last fragment must agree on the visible line edge.");
            var space = row.HitMap.Cells.First(c => sentence[c.Start] == ' ');
            Check(space.Right - space.Left > font.MeasureTextWidth(" "), "The appropriate logical space owns its visual expansion.");
        }
        foreach (float scale in new[] { 1f, 1.5f })
        {
            font.ScaleX = scale;
            font.AdvanceReduction = 0;
            float normal = font.MeasureTextWidth("Hello");
            float secondOrigin = font.GetTextHitMap("HH").Cells[1].Left;
            foreach (int offset in new[] { 2, -2 })
            {
                font.AdvanceReduction = offset;
                float expected = normal - 5 * offset;
                Check(Math.Abs(font.MeasureTextWidth("Hello") - expected) < .01f &&
                    Math.Abs(font.GetTextHitMap("Hello").CaretX(5) - expected) < .01f &&
                    Math.Abs(font.MeasureTextWidth("H\nHello\nH") - expected) < .01f,
                    "Tracking applies once per UTF-16 unit on each line at the active scale.");
                foreach (string sample in new[] { "fi", "אב", "A👩‍💻", "e\u0301", "لَا", "H\tH", "co\u00adoperate" })
                {
                    var cells = font.GetTextHitMap(sample).Cells;
                    Check(cells.All(c => c.Right >= c.Left) && Math.Abs(cells.Max(c => c.Right) - font.LayoutText(sample).Width) < .02f,
                        "Adjusted grapheme advances and hit geometry diverged for " + sample);
                }
                g.Clear(Color.Transparent);
                g.SetColor(Color.White);
                g.DrawStringF("HH", 5, 44);
                var adjusted = driver.ReadArgb(pixels);
                g.Clear(Color.Transparent);
                g.DrawStringF("H", 5, 44);
                g.DrawStringF("H", 5 + secondOrigin - offset, 44);
                Check(adjusted.SequenceEqual(driver.ReadArgb(pixels)), "Glyph ink follows the same adjusted origins as hit testing.");
            }
        }
        font.ScaleX = 1;
        font.AdvanceReduction = 1000;
        Check(font.MeasureTextWidth("Hello") == 0 && font.GetTextHitMap("Hello").Cells.All(c => c.Right >= c.Left),
            "Extreme tracking cannot reverse caret cells.");
        font.AdvanceReduction = 0;
        g.PrepareForReuse();
    }

    public static void ReadOnlyRetainedGeometry()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        const string text = "Aאב\n字";
        var bounds = new Rect(0, 0, 160, 80);
        var initial = font.GetWordWrappedSubStrings(text, bounds);
        var layout = initial.Layout;
        var line = layout.Lines[0];
        var fragment = line.Fragments[0];
        var cell = line.HitMap.Cells[0];
        var oldCaret = layout.GetCaretPosition(new(1, TextAffinity.Upstream));
        var oldSelection = layout.Selection(0, 3).ToArray();

        initial.Strings[0] = "replacement";
        initial.StringDimensions[0] = new(1, 1);
        var later = font.GetWordWrappedSubStrings(text, bounds);
        if (!ReferenceEquals(layout, later.Layout) || later.Strings[0] != line.Text ||
            later.StringDimensions[0] != new Vector2(line.Width, layout.LineHeight))
            throw new Exception("Legacy writable strings and sizes must be isolated from the next measurement and its retained layout.");

        CheckReadOnly(layout.Lines, line with { Width = 0 });
        CheckReadOnly(line.Fragments, fragment with { X = fragment.X + 75 });
        CheckReadOnly(line.HitMap.Cells, cell with { Left = cell.Left + 75 });
        if (layout.GetCaretPosition(new(1, TextAffinity.Upstream)) != oldCaret || !layout.Selection(0, 3).SequenceEqual(oldSelection))
            throw new Exception("Draw and editing geometry must stay fixed when callers inspect a cached layout.");

        static void CheckReadOnly<T>(IReadOnlyList<T> list, T replacement)
        {
            if (list is not IList<T> items) return;
            try { items[0] = replacement; }
            catch (NotSupportedException) { return; }
            throw new Exception($"A published layout allows callers to overwrite a {typeof(T).Name}.");
        }
    }

    public static void BoundWrappedLayoutCache()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        var bounds = new Rect(0, 0, 180, 80);
        const string shortText = "ภาษาไทย";
        var cached = font.GetWordWrappedSubStrings(shortText, bounds).Layout;
        if (!ReferenceEquals(cached, font.GetWordWrappedSubStrings(shortText, bounds).Layout))
            throw new Exception("Ordinary wrapped text should keep its positioned layout.");

        var longText = new string('A', 4097);
        var first = font.GetWordWrappedSubStrings(longText, bounds);
        var second = font.GetWordWrappedSubStrings(longText, bounds);
        if (ReferenceEquals(first.Layout, second.Layout) || !first.Strings.SequenceEqual(second.Strings) ||
            !first.StringDimensions.SequenceEqual(second.StringDimensions))
            throw new Exception("The legacy wrapping helper must measure long text without keeping it in its cache.");

        font.DictionaryBreaks = new DictionaryLineBreaks(new EngineResources(app.Resources));
        var reordered = font.LayoutText(shortText, bounds.Width);
        if (ReferenceEquals(reordered, cached) || !ReferenceEquals(reordered, font.GetWordWrappedSubStrings(shortText, bounds).Layout))
            throw new Exception("The legacy helper must share the layout from the current dictionary context.");
    }

    public static void VerticalDictionaryChanges()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var resources = new ResourceManager();
        const string text = "ภาษาไทย";
        var segmented = font.DictionaryBreaks;
        var joined = FontFixture.MountThaiDictionary(resources, text);
        float height = font.LayoutVerticalText(text[..5]).Height + .1f;
        font.DictionaryBreaks = joined;
        var first = font.LayoutVerticalText(text, height);
        if (first.Layers[0].Lines[0].End != 5) throw new Exception("Unsegmented text should use the longest fitting column.");
        var label = new UiLabelNode { Font = font, Text = text, VerticalColumns = VerticalColumnOrder.RightToLeft };
        var originalLabel = label.BuildVerticalLayout(font, height, label.VerticalColumns.Value);
        if (!ReferenceEquals(first, originalLabel)) throw new Exception("The label should retain the font's vertical layout.");

        font.DictionaryBreaks = segmented;
        var current = font.LayoutVerticalText(text, height);
        if (current.Layers[0].Lines[0].End != 4 || !ReferenceEquals(current, font.LayoutVerticalText(text, height)) ||
            !ReferenceEquals(current, label.BuildVerticalLayout(font, height, label.VerticalColumns.Value)))
            throw new Exception("The selected dictionary must replace the positioned columns in both font and label caches.");
        var wordStart = new TextCaret(4);
        var caret = current.GetCaretPosition(wordStart);
        if (caret == first.GetCaretPosition(wordStart) || current.HitTestCaret(caret.X, caret.Y) != wordStart ||
            current.Selection(4, text.Length).Any(rect => rect.X != caret.X) ||
            font.MeasureVerticalText(text, height) != new Vector2(current.Width, current.Height))
            throw new Exception("Vertical measurement, hit testing and selection must all use the new word break.");

        using var image = driver.CreateRenderTarget(140, 160);
        var g = image.GetGraphics(app.Render);
        try
        {
            g.Clear(Color.Transparent);
            font.DrawVertical(g, first, 5, 5, Color.White);
            var previousInk = driver.ReadArgb(image);
            g.Clear(Color.Transparent);
            font.DrawVerticalString(g, text, 5, 5, Color.White, height);
            var currentInk = driver.ReadArgb(image);
            g.Clear(Color.Transparent);
            font.DrawVertical(g, current, 5, 5, Color.White);
            if (currentInk.SequenceEqual(previousInk) || !currentInk.SequenceEqual(driver.ReadArgb(image)))
                throw new Exception("Direct drawing must paint the changed columns from the retained layout.");
        }
        finally { g.PrepareForReuse(); }
    }

    public static void EllipsisUsesVisibleSourceCaret()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(24);
        foreach (var (text, prefix) in new[] { ("ABCDEFGH", "AB"), ("אבגדוזח", "אב"), ("א\u200fבגדוזח", "א\u200fב") })
        {
            float width = font.MeasureTextWidth(prefix + "…") + .1f;
            var layout = font.LayoutText(text, width, wrap: false, maxLines: 1, trimming: TextTrimming.Ellipsis);
            var row = layout.Lines.Single();
            if (row.Length != prefix.Length || row.Text != prefix + "…") throw new Exception("Expected a clipped horizontal row.");
            CheckMap(row.HitMap, row.Length, caret => layout.GetCaretPosition(caret).X);
        }

        foreach (var (text, prefix) in new[] { ("甲乙丙丁", "甲乙"), ("אבגדוזח", "אב") })
        {
            float height = font.LayoutVerticalText(prefix + "…").Height + .1f;
            var vertical = font.LayoutVerticalText(text, height, maxColumns: 1, trimming: TextTrimming.Ellipsis);
            var column = vertical.Layers[0].Lines.Single();
            if (!column.Ellipsized || column.End != prefix.Length) throw new Exception("Expected a clipped vertical column.");
            CheckMap(column.Map, column.End, caret => vertical.GetCaretPosition(caret).Y);
        }

        var onlyEllipsis = font.LayoutText("甲甲甲", font.MeasureTextWidth("…") + .1f,
            wrap: false, maxLines: 1, trimming: TextTrimming.Ellipsis).Lines.Single();
        var onlyMarker = onlyEllipsis.HitMap.Cells.Single();
        var onlyCaret = onlyEllipsis.HitMap.HitTestCaret((onlyMarker.Left + onlyMarker.Right) / 2);
        if (onlyEllipsis.Length != 0 || onlyCaret.Offset != 0 || onlyEllipsis.HitMap.CaretX(onlyCaret) != onlyMarker.Left ||
            onlyEllipsis.HitMap.MoveCaret(onlyCaret, 1) != onlyCaret)
            throw new Exception("An ellipsis-only line has one source position before the marker.");

        static void CheckMap(TextHitMap map, int end, Func<TextCaret, float> position)
        {
            var marker = map.Cells.Single(c => c.Start == end && c.End == end);
            var preceding = map.Cells.Single(c => c.Start < end && c.End == end);
            float edge = preceding.RightToLeft ? preceding.Left : preceding.Right;
            var upstream = new TextCaret(end, TextAffinity.Upstream);
            var downstream = new TextCaret(end);
            if (MathF.Abs(position(upstream) - edge) > .001f || MathF.Abs(position(downstream) - edge) > .001f)
                throw new Exception($"A caret at the retained source edge must be at {edge}, got {position(upstream)} and {position(downstream)}.");
            float width = marker.Right - marker.Left;
            foreach (float fraction in new[] { .25f, .75f })
            {
                var hit = map.HitTestCaret(marker.Left + width * fraction);
                if (hit.Offset != end || MathF.Abs(position(hit) - edge) > .001f)
                    throw new Exception("A click on the ellipsis must resolve to the visible source edge.");
            }
            int towardMarker = marker.Left < edge ? -1 : 1;
            float facingEdge = towardMarker < 0 ? marker.Right : marker.Left;
            if ((MathF.Abs(facingEdge - edge) <= .001f && map.MoveCaret(downstream, towardMarker) != downstream) ||
                map.Selection(end, end + 1).Any())
                throw new Exception("Keyboard navigation and selection must skip the synthetic ellipsis.");
        }
    }

    public static void JustificationKeepsInvisibleCaretEdges()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(22);
        foreach (var (text, firstLine) in new[] { ("甲\u200b乙丙丁", "甲\u200b乙"), ("א\u200bב גדוז", "א\u200bב") })
        {
            float width = font.MeasureTextWidth(firstLine + " ") + .25f;
            var layout = font.LayoutText(text, width, alignment: TextAlignment.Justify);
            var line = layout.Lines[0];
            if (layout.Lines.Count < 2 || line.Text != firstLine || Math.Abs(line.Width - width) > .001f)
                throw new Exception($"Expected a justified soft line with an invisible break, got '{line.Text}' at {line.Width}.");
            var map = line.HitMap;
            var prior = map.Cells.Single(c => c.End == 1);
            var following = map.Cells.Single(c => c.Start == 2);
            float edge = prior.RightToLeft ? prior.Left : prior.Right;
            if (Math.Abs((following.RightToLeft ? following.Right : following.Left) - edge) > .001f)
                throw new Exception("The justified gap must join the neighboring visible cells.");
            foreach (var caret in new[] { new TextCaret(1, TextAffinity.Upstream), new TextCaret(1),
                new TextCaret(2, TextAffinity.Upstream), new TextCaret(2) })
            {
                float x = layout.GetCaretPosition(caret).X;
                if (Math.Abs(x - edge) > .001f)
                    throw new Exception($"The invisible break caret {caret} must meet the justified cells at {edge}, got {x}.");
            }
            if (layout.Selection(1, 2).Any(box => box.Width > 0)) throw new Exception("The invisible break itself has no selected ink.");

            var current = map.HitTestCaret(float.NegativeInfinity);
            for (int i = 0; i < 8; i++)
            {
                var next = map.MoveCaret(current, 1);
                if (map.CaretX(next) + .001f < map.CaretX(current))
                    throw new Exception("Rightward movement must not step backward at a justified invisible break.");
                current = next;
            }
        }
    }

    public static void TrackingGapHitsNearestEdge()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var asset = new EngineResources(app.Resources).NotoSansCjk.Load();
        using var data = new FontCache(app.Render);
        var face = data.Sources.LoadResidentFace(asset.Value.Bytes, 2);
        using var font = new TrueTypeFont(22, 0, new FontStyleDefinition { Font = "Tracking test", Spacing = 12 }, data, _ => face);
        foreach (string text in new[] { "AB", "A\u202e甲乙\u202cB" })
        {
            var layout = font.LayoutText(text);
            CheckGaps(layout.Lines.Single().HitMap, x => layout.HitTestCaret(x, 0), caret => layout.GetCaretPosition(caret).X);
        }
        var vertical = font.LayoutVerticalText("AB");
        var column = vertical.Layers[0].Lines.Single();
        CheckGaps(column.Map, y => vertical.HitTestCaret(column.Left, y), caret => vertical.GetCaretPosition(caret).Y);

        static void CheckGaps(TextHitMap map, Func<float, TextCaret> hit, Func<TextCaret, float> position)
        {
            int gaps = 0;
            for (int i = 1; i < map.Cells.Count; i++)
            {
                var left = map.Cells[i - 1];
                var right = map.Cells[i];
                float gap = right.Left - left.Right;
                if (gap <= 1) continue;
                gaps++;
                var leftEdge = left.RightToLeft ? new TextCaret(left.Start) : new TextCaret(left.End, TextAffinity.Upstream);
                var rightEdge = right.RightToLeft ? new TextCaret(right.End, TextAffinity.Upstream) : new TextCaret(right.Start);
                if (!Visits(leftEdge, rightEdge, 1) || !Visits(rightEdge, leftEdge, -1))
                    throw new Exception($"Visual movement must visit both edges of the tracking gap at {left.Right} and {right.Left}.");
                foreach (var (sample, expected, coordinate) in new[]
                {
                    (left.Right, leftEdge, left.Right), (left.Right + gap / 4, leftEdge, left.Right),
                    (right.Left - gap / 4, rightEdge, right.Left), (right.Left, rightEdge, right.Left)
                })
                {
                    var actual = hit(sample);
                    if (actual != expected || Math.Abs(position(actual) - coordinate) > .001f)
                        throw new Exception($"A hit at {sample} between {left.Right} and {right.Left} reached {actual}, expected {expected} at {coordinate}.");
                }
            }
            if (gaps == 0) throw new Exception("Expected positive spacing between shaped cells.");

            bool Visits(TextCaret from, TextCaret to, int direction)
            {
                int limit = map.HasControlStops ? 2 * (map.Cells.Count + map.InvisibleCells.Count) : 1;
                for (int i = 0; i < limit; i++)
                {
                    var next = map.MoveCaret(from, direction);
                    float difference = position(next) - position(to);
                    if (next == to || (map.HasControlStops && next.Offset == to.Offset && Math.Abs(difference) <= .001f)) return true;
                    if (next == from || difference * direction > .001f) return false;
                    from = next;
                }
                return false;
            }
        }
    }

    public static void OverlappingCaretsFollowVisualEdges()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var asset = new EngineResources(app.Resources).NotoSansCjk.Load();
        using var data = new FontCache(app.Render);
        var face = data.Sources.LoadResidentFace(asset.Value.Bytes, 2);
        using var font = new TrueTypeFont(22, 0, new FontStyleDefinition { Font = "Overlap test", Spacing = -8 }, data, _ => face);
        foreach (string text in new[] { "甲乙丙", "甲\u200e乙丙", "\u202e甲乙丙\u202c" })
            CheckOrder(font.LayoutText(text).Lines.Single().HitMap);
        CheckOrder(font.LayoutVerticalText("ABC").Layers[0].Lines.Single().Map);
        CheckOrder(font.LayoutVerticalText("\u202eABC\u202c").Layers[0].Lines.Single().Map);

        static void CheckOrder(TextHitMap map)
        {
            if (!map.Cells.Zip(map.Cells.Skip(1)).Any(pair => pair.First.Right > pair.Second.Left))
                throw new Exception("Expected overlapping glyph cells.");

            var visited = new List<TextCaret> { map.HitTestCaret(float.NegativeInfinity) };
            for (int i = 0; i < 16; i++)
            {
                var current = visited[^1];
                var next = map.MoveCaret(current, 1);
                if (next == current) break;
                if (map.CaretX(next) < map.CaretX(current))
                    throw new Exception($"Visual movement reversed from {current} at {map.CaretX(current)} to {next} at {map.CaretX(next)}.");
                visited.Add(next);
            }

            var positions = visited.Select(map.CaretX).ToHashSet();
            if (map.Cells.Any(cell => !positions.Contains(cell.Left) || !positions.Contains(cell.Right)) ||
                map.InvisibleCells?.Any(control => !visited.Any(c => c.Offset == control.Start) || !visited.Any(c => c.Offset == control.End)) == true)
                throw new Exception("Every visual insertion edge in the overlapping text must remain reachable.");
            var caret = visited[^1];
            for (int i = visited.Count - 2; i >= 0; i--)
            {
                caret = map.MoveCaret(caret, -1);
                if (caret != visited[i]) throw new Exception("Reverse movement must revisit the same visual caret edges.");
            }
        }
    }

    public static void OverlappingCellsHitNearestEdge()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var asset = new EngineResources(app.Resources).NotoSansCjk.Load();
        using var data = new FontCache(app.Render);
        var face = data.Sources.LoadResidentFace(asset.Value.Bytes, 2);
        using var font = new TrueTypeFont(22, 0, new FontStyleDefinition { Font = "Overlap hit test", Spacing = -8 }, data, _ => face);
        foreach (string text in new[] { "甲乙丙", "甲\u200e乙丙", "\u202e甲乙丙\u202c" })
            CheckHits(font.LayoutText(text).Lines.Single().HitMap);
        CheckHits(font.LayoutVerticalText("ABC").Layers[0].Lines.Single().Map);

        // An inner cell can end before the outer cell that precedes it visually.
        CheckHits(new TextHitMap([new(0, 1, 0, 50, false), new(1, 2, 20, 32, false)]));

        static void CheckHits(TextHitMap map)
        {
            if (!map.Cells.Zip(map.Cells.Skip(1)).Any(pair => pair.First.Right > pair.Second.Left))
                throw new Exception("Expected overlapping visual cells.");
            float[] edges = map.Cells.SelectMany(c => new[] { c.Left, c.Right }).Distinct().Order().ToArray();
            var positions = edges.Concat(edges.Zip(edges.Skip(1)).SelectMany(pair => new[]
            {
                pair.First + (pair.Second - pair.First) * .25f,
                pair.First + (pair.Second - pair.First) * .75f,
            })).Append(float.PositiveInfinity).Prepend(float.NegativeInfinity);
            foreach (float x in positions)
            {
                float expected = x == float.NegativeInfinity ? edges[0] : x == float.PositiveInfinity ? edges[^1]
                    : edges.MinBy(edge => MathF.Abs(x - edge));
                float actual = map.CaretX(map.HitTestCaret(x));
                if (MathF.Abs(actual - expected) > .001f)
                    throw new Exception($"An overlapping hit at {x} reached {actual}, expected the nearest visual edge at {expected}.");
            }
        }
    }

    public static void HardBreakKeepsOverlappingCaretEdges()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var asset = new EngineResources(app.Resources).NotoSansCjk.Load();
        using var data = new FontCache(app.Render);
        var face = data.Sources.LoadResidentFace(asset.Value.Bytes, 2);
        using var font = new TrueTypeFont(22, 0, new FontStyleDefinition { Font = "Overlapping break", Spacing = -8 }, data, _ => face);

        const string row = "甲i";
        var horizontal = font.LayoutText(row);
        var broken = font.LayoutText(row + "\r\n甲");
        var first = broken.Lines[0];
        var selection = broken.Selection(row.Length, row.Length + 2).Single();
        Check(horizontal.Width, first.Width, horizontal.Lines[0].HitMap, first.HitMap, selection.X, selection.Width);

        const string sideways = "Wi";
        var vertical = font.LayoutVerticalText(sideways);
        var brokenVertical = font.LayoutVerticalText(sideways + "\r\n甲", maxColumns: 1);
        var band = brokenVertical.Selection(sideways.Length, sideways.Length + 2).Single();
        Check(vertical.Height, brokenVertical.Height, vertical.Layers[0].Lines[0].Map, brokenVertical.Layers[0].Lines[0].Map, band.Y, band.Height);

        var rtlCells = new TextCell[] { new(1, 2, 0, 6, true), new(0, 1, -2, 20, true) };
        var rtlPlain = new TextHitMap(rtlCells);
        var rtlBreak = new TextHitMap(rtlCells, lineBreak: new(2, 3, -8, 0, true));
        var rtlBand = rtlBreak.Selection(2, 3).Single();
        if (rtlBand.Right != -2 || rtlBand.Left != -10 || rtlBreak.HitTestCaret(-1) != rtlPlain.HitTestCaret(-1) ||
            rtlBreak.HitTestCaret(-6) != new TextCaret(2, TextAffinity.Upstream))
            throw new Exception("The RTL break marker must face outward beyond the first visible cell.");

        static void Check(float advance, float brokenAdvance, TextHitMap plain, TextHitMap broken, double selectionStart, double selectionSize)
        {
            float outerEdge = plain.Cells.Max(cell => cell.Right);
            if (outerEdge <= advance + .1f || advance != brokenAdvance)
                throw new Exception("Expected a whole glyph cell to extend past the natural advance of both layouts.");
            foreach (float x in new[] { outerEdge - .1f, outerEdge })
            {
                var expected = plain.HitTestCaret(x);
                var actual = broken.HitTestCaret(x);
                if (expected != actual)
                    throw new Exception($"The break marker intercepted a visible glyph caret at {x}. Expected {expected}, reached {actual}.");
            }
            var marker = broken.LineBreak!.Value;
            if (marker.Start != 2 || marker.End != 4 || selectionStart != outerEdge || selectionSize <= 0 ||
                broken.HitTestCaret((float)(selectionStart + selectionSize / 2)) != new TextCaret(2, TextAffinity.Upstream))
                throw new Exception("The complete CRLF range must be selected and hit at the marker outside the visible text.");
        }
    }

    public static void RetainedDrawing()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var surface = driver.CreateRenderTarget(100, 100);
        var g = surface.GetGraphics(app.Render);
        try
        {
            using var trueType = app.Fonts.Create(20);
            var retained = trueType.LayoutText("AB");
            int[] Draw(TextLayout layout)
            {
                g.Clear(Color.Transparent);
                g.SetColor(Color.White);
                g.DrawText(layout, 4, 4);
                return driver.ReadArgb(surface);
            }
            var originalPixels = Draw(retained);
            var selection = retained.Selection(0, 2).Single();
            trueType.Ascent += 9;
            if (!originalPixels.Any(pixel => pixel != 0) || !Draw(retained).SequenceEqual(originalPixels) ||
                retained.Selection(0, 2).Single() != selection)
                throw new Exception("The original ink and selection must survive a change to the font ascent.");
            var wrapBounds = new Rect(0, 0, 90, 100);
            var retainedWrapped = trueType.GetWordWrappedSubStrings("AB", wrapBounds).Layout;
            trueType.EnableLayer(0, false);
            if (!Draw(retained).SequenceEqual(originalPixels) || Draw(trueType.LayoutText("AB")).Any(pixel => pixel != 0))
                throw new Exception("Changing a layer must affect new layouts while preserving the original ink.");
            var updatedWrapped = trueType.GetWordWrappedSubStrings("AB", wrapBounds).Layout;
            if (!Draw(retainedWrapped).SequenceEqual(originalPixels) || ReferenceEquals(updatedWrapped, retainedWrapped) ||
                Draw(updatedWrapped).Any(pixel => pixel != 0))
                throw new Exception("Layer changes must invalidate cached wrapped layouts while preserving existing snapshots.");
            trueType.LayoutCachingEnabled = false;
            if (ReferenceEquals(trueType.GetWordWrappedSubStrings("AB", wrapBounds).Layout, updatedWrapped) ||
                ReferenceEquals(trueType.GetWordWrappedSubStrings("AB", wrapBounds).Layout,
                    trueType.GetWordWrappedSubStrings("AB", wrapBounds).Layout))
                throw new Exception("Disabling font caching must also bypass the wrapped layout cache.");

            using var fields = new FieldFont();
            using var shared = new SharedFont();
            foreach (BarFont font in new BarFont[] { fields, shared })
            {
                g.SetFont(font);
                var old = font.LayoutText("AB");
                var before = Draw(old);
                font.Advance = 15;
                if (old.Width != 20 || old.GetCaretPosition(new(2)).X != 20 || before.Count(pixel => pixel != 0) != 20 ||
                    !Draw(old).SequenceEqual(before) || Draw(font.LayoutText("AB")).Count(pixel => pixel != 0) != 30 ||
                    g.Font != font)
                    throw new Exception("Custom font drawing must keep the advances captured in the retained layout.");
            }

            g.Clear(Color.Transparent);
            g.Translate(5, 6);
            g.DrawPreparedRun(shared.PrepareRun("AB", null, 0), 7, 8, 2, 3);
            if (driver.ReadArgb(surface).Count(pixel => pixel != 0) != 180 || driver.ReadArgb(surface)[14 * surface.Width + 12] == 0)
                throw new Exception("Scaled custom runs must receive the scale and translated drawing origin.");
        }
        finally
        {
            g.PrepareForReuse();
        }
    }

    public static void LigatureFitting()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var source = FontFixture.Open("LigatureFitFixture.ttf");
        using var bytes = new MemoryStream();
        source.CopyTo(bytes);
        var face = data.Sources.LoadFace(bytes.ToArray());
        using var font = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "Ligature Fit" }, data, _ => face);

        // The independently shaped fixture gives f, ff, ffi and ffnin advances of 600, 1200, 400 and 350 units.
        if (font.MeasureTextWidth("f") != 60 || font.MeasureTextWidth("ff") != 120 ||
            font.MeasureTextWidth("ffi") != 40 || font.MeasureTextWidth("ffi…") != 50 || font.MeasureTextWidth("ffnin") != 35)
            throw new Exception("The imported font did not shape to the reference ligature advances.");

        var wrapped = font.LayoutText("ffix", 40).Lines[0];
        var rtl = font.LayoutText(TextParagraphDirection.RightToLeft, "ffix", 40).Lines[0];
        var later = font.LayoutText("AAAffix", 100).Lines[0];
        var longer = font.LayoutText("ffninx", 35).Lines[0];
        var plain = font.LayoutText("ffi", 40, wrap: false, trimming: TextTrimming.Ellipsis).Lines.Single();
        var trimmed = font.LayoutText("ffix", 50, wrap: false, trimming: TextTrimming.Ellipsis).Lines.Single();
        var wrappedTrimmed = font.LayoutText("ffix", 50, maxLines: 1, trimming: TextTrimming.Ellipsis).Lines.Single();
        var vertical = font.LayoutVerticalText("ffix", 40, maxColumns: 1);
        float verticalLimit = font.LayoutVerticalText("…").Height + 40;
        var verticalTrimmed = font.LayoutVerticalText("ffix", verticalLimit, maxColumns: 1, trimming: TextTrimming.Ellipsis);
        var markdown = new UiMarkdownLayout(new("ffix"), new UiMarkdownStyle { Font = font }, 40, _ => null);
        var scoped = font.LayoutText("ffix", [new("liga", 0, 2, 1)], 40).Lines[0];
        var legacy = font.GetWordWrappedSubStrings("ffix", new(0, 0, 40, 300)).Strings[0];
        if (wrapped.Text != "ffi" || wrapped.Width != 40 || rtl.Text != "ffi" || rtl.Width != 40 ||
            later.Text != "AAAffi" || later.Width != 100 || legacy != "ffi" ||
            longer.Text != "ffnin" || longer.Width != 35 || plain.Text != "ffi" || plain.Width != 40 ||
            trimmed.Text != "ffi…" || trimmed.Length != 3 || trimmed.Width != 50 ||
            wrappedTrimmed.Text != "ffi…" || wrappedTrimmed.Length != 3 || wrappedTrimmed.Width != 50 ||
            vertical.Height != 40 || vertical.Selection(0, 3).Sum(box => box.Height) != 40 ||
            verticalTrimmed.Height != verticalLimit || verticalTrimmed.Selection(0, 3).Sum(box => box.Height) != 40 ||
            markdown.Runs[0].Text != "ffi" || markdown.Runs[0].Bounds.Width != 40 || scoped.Text != "f" || scoped.Width != 60)
            throw new Exception($"Ligature fitting: wrapped '{wrapped.Text}'/{wrapped.Width}, RTL '{rtl.Text}'/{rtl.Width}, later '{later.Text}'/{later.Width}, " +
                $"legacy '{legacy}', longer '{longer.Text}'/{longer.Width}, " +
                $"plain '{plain.Text}'/{plain.Width}, trimmed '{trimmed.Text}'/{trimmed.Width}, wrapped and trimmed '{wrappedTrimmed.Text}'/{wrappedTrimmed.Width}, " +
                $"vertical {vertical.Height}/{vertical.Selection(0, 3).Sum(box => box.Height)}, vertical and trimmed {verticalTrimmed.Height}/{verticalTrimmed.Selection(0, 3).Sum(box => box.Height)} " +
                $"at {verticalLimit}, Markdown '{markdown.Runs[0].Text}'/{markdown.Runs[0].Bounds.Width}, ligature disabled '{scoped.Text}'/{scoped.Width}.");

        string longLine = new('f', 100_000);
        int probes = 0;
        int fit = TextLineBreaker.FitBoundaries(longLine, 0, longLine.Length, i => i, i =>
        {
            probes++;
            return i <= 256;
        }, pendingContextStart: (_, end) => end - 2);
        if (fit != 256 || probes > 40)
            throw new Exception($"New ligature starts beyond the first overflow extended the search to {probes} probes for offset {fit}.");
    }

    public static void ContextualFitting()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var source = FontFixture.Open("ContextualFitFixture.ttf");
        using var bytes = new MemoryStream();
        source.CopyTo(bytes);
        var face = data.Sources.LoadFace(bytes.ToArray());
        using var font = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "Contextual Fit" }, data, _ => face);

        // The fixture generator verifies these advances independently with HarfBuzz.
        (string Word, int[] Widths)[] cases =
        [
            ("abcd", [60, 70, 80, 35]), // GSUB context
            ("efgh", [10, 70, 80, 35]), // GSUB backtrack and lookahead
            ("ijkl", [60, 70, 80, 35]), // GSUB reverse chaining
            ("mnop", [60, 70, 80, 35]), // GPOS extension with lookahead
            ("qrrs", [60, 60, 60, 30]), // GPOS pair that skips two marks
            ("uvwx", [60, 70, 80, 35]), // GPOS context with multiple input glyphs
        ];
        float verticalEllipsis = font.LayoutVerticalText("…").Height;
        foreach (var (word, widths) in cases)
        {
            for (int i = 1; i <= word.Length; i++)
            {
                string prefix = word[..i];
                if (font.MeasureTextWidth(prefix) != widths[i - 1] || font.MeasureTextWidth(prefix + "…") != widths[i - 1] + 10)
                    throw new Exception($"Unexpected shaping advance for '{prefix}'.");
            }

            string text = word + "Z";
            float width = widths[^1];
            var wrapped = font.LayoutText(text, width).Lines[0];
            var unwrapped = font.LayoutText(word, width, wrap: false, trimming: TextTrimming.Ellipsis).Lines.Single();
            var trimmed = font.LayoutText(text, width + 10, wrap: false, trimming: TextTrimming.Ellipsis).Lines.Single();
            var wrappedTrimmed = font.LayoutText(text, width + 10, maxLines: 1, trimming: TextTrimming.Ellipsis).Lines.Single();
            var vertical = font.LayoutVerticalText(text, width, maxColumns: 1);
            var verticalTrimmed = font.LayoutVerticalText(text, width + verticalEllipsis, maxColumns: 1, trimming: TextTrimming.Ellipsis);
            var markdown = new UiMarkdownLayout(new(text), new UiMarkdownStyle { Font = font }, width, _ => null);
            if (wrapped.Text != word || wrapped.Width != width || unwrapped.Text != word || unwrapped.Width != width ||
                trimmed.Text != word + "…" || trimmed.Length != word.Length || trimmed.Width != width + 10 ||
                wrappedTrimmed.Text != trimmed.Text || wrappedTrimmed.Length != trimmed.Length || wrappedTrimmed.Width != trimmed.Width ||
                vertical.Height != width || verticalTrimmed.Height != width + verticalEllipsis ||
                markdown.Runs[0].Text != word || markdown.Runs[0].Bounds.Width != width)
                throw new Exception($"Contextual fitting for '{word}': wrapped '{wrapped.Text}'/{wrapped.Width}, " +
                    $"unwrapped '{unwrapped.Text}'/{unwrapped.Width}, trimmed '{trimmed.Text}'/{trimmed.Width}, " +
                    $"wrapped and trimmed '{wrappedTrimmed.Text}'/{wrappedTrimmed.Width}, vertical {vertical.Height}, " +
                    $"vertical and trimmed {verticalTrimmed.Height}, Markdown '{markdown.Runs[0].Text}'/{markdown.Runs[0].Bounds.Width}.");
        }

        const string breakable = "ab\u200bcd";
        const string earlierBreak = "ab\u200b";
        if (font.MeasureTextWidth(breakable) != 35 || font.MeasureTextWidth(earlierBreak) != 70 ||
            !DictionaryLineBreaks.Standalone.Opportunities(breakable + "Z")[earlierBreak.Length])
            throw new Exception("A legal break must split the contextual rule and invalidate the shorter prefix.");
        CheckWrap(breakable + "Z", 35, breakable, 35);
        CheckWrap("A " + breakable + "Z", 55, "A", 10);

        if (font.MeasureTextWidth("Ay ") != 25 || font.MeasureTextWidth("Ay") != 70)
            throw new Exception("Removing a trailing space must invalidate the contextual rule.");
        CheckWrap("Ay Z", 45, "A", 10);
        CheckWrap("y Z", 45, "y", 60);
        var editable = ParagraphComposer.Layout(font, "Ay Z", 45, true, 1, TextAlignment.Left, TextTrimming.None,
            font.LayoutLineSpacing, editable: true).Lines[0];
        if (editable.Text != "Ay " || editable.Width != 25)
            throw new Exception($"Editable wrapping should keep the space and its context, got '{editable.Text}'/{editable.Width}.");

        void CheckWrap(string text, float limit, string expected, float advance)
        {
            var horizontal = font.LayoutText(text, limit).Lines[0];
            var vertical = font.LayoutVerticalText(text, limit, maxColumns: 1);
            var markdown = new UiMarkdownLayout(new(text), new UiMarkdownStyle { Font = font }, limit, _ => null);
            if (horizontal.Text != expected || horizontal.Width != advance || vertical.Height != advance ||
                markdown.Runs[0].Text != expected || markdown.Runs[0].Bounds.Width != advance)
                throw new Exception($"Wrapping '{text}': horizontal '{horizontal.Text}'/{horizontal.Width}, " +
                    $"vertical {vertical.Height}, Markdown '{markdown.Runs[0].Text}'/{markdown.Runs[0].Bounds.Width}.");
        }

        var disabled = font.LayoutText("ZabcdZ", [new("calt", 0, 2, 1)], 105).Lines[0];
        var enabled = font.LayoutText("ZabcdZ", 105).Lines[0];
        if (disabled.Text != "Z" || enabled.Text != "Zabcd" || enabled.Width != 105)
            throw new Exception($"Contextual fitting with scoped features: enabled '{enabled.Text}', disabled '{disabled.Text}'.");
    }

    public static void JustificationPreservesShapedRuns()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var source = FontFixture.Open("ContextualFitFixture.ttf");
        using var bytes = new MemoryStream();
        source.CopyTo(bytes);
        var face = data.Sources.LoadFace(bytes.ToArray());
        using var font = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "Contextual Justification" }, data, _ => face);
        using var image = driver.CreateRenderTarget(100, 120);
        var graphics = image.GetGraphics(app.Render);
        try
        {
            const int naturalWidth = 35, split = 15, extra = 5, x = 4;
            // Contextual substitution and positioning both reduce an advance across the invisible break.
            foreach (string sourceText in new[] { "ab\u200bcdZ", "uv\u200bwxZ" })
            {
                var natural = font.LayoutText(sourceText, naturalWidth, maxLines: 1);
                foreach (int width in new[] { naturalWidth, naturalWidth + extra })
                {
                    var justified = font.LayoutText(sourceText, width, maxLines: 1, alignment: TextAlignment.Justify);
                    var row = justified.Lines.Single();
                    int added = width - naturalWidth;
                    var atBreak = new TextCaret(3);
                    if (row.Text != sourceText[..^1] || row.Width != width || justified.Width != width ||
                        justified.GetCaretPosition(atBreak).X != split + added || justified.HitTestCaret(split + added, 0) != atBreak ||
                        justified.Selection(0, row.Length).Max(box => box.X + box.Width) != width)
                        throw new Exception($"The justified row at {width} retained '{row.Text}' at width {row.Width}.");

                    graphics.Clear(Color.Transparent);
                    graphics.SetColor(Color.White);
                    graphics.DrawText(justified, x, 0);
                    var actual = driver.ReadArgb(image);
                    graphics.Clear(Color.Transparent);
                    graphics.ClippingRectangle = new(0, 0, x + split, image.Height);
                    graphics.DrawText(natural, x, 0);
                    graphics.ClippingRectangle = new(x + split + added, 0, image.Width - x - split - added, image.Height);
                    graphics.DrawText(natural, x + added, 0);
                    graphics.ClippingRectangle = new(0, 0, image.Width, image.Height);
                    if (!actual.Any(pixel => pixel != 0) || !actual.SequenceEqual(driver.ReadArgb(image)))
                        throw new Exception("Only the glyphs after the justification gap should move on the rendered row.");
                }
            }

            using var ligatureSource = FontFixture.Open("LigatureFitFixture.ttf");
            using var ligatureBytes = new MemoryStream();
            ligatureSource.CopyTo(ligatureBytes);
            var ligatureFace = data.Sources.LoadFace(ligatureBytes.ToArray());
            using var ligatureFont = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "Ligature Justification" }, data, _ => ligatureFace);
            const string ligatureText = "f\u200bfix";
            var plainLigature = ligatureFont.LayoutText(ligatureText, 45, maxLines: 1).Lines.Single();
            var justifiedLigature = ligatureFont.LayoutText(ligatureText, 45, maxLines: 1, alignment: TextAlignment.Justify).Lines.Single();
            if (justifiedLigature.Text != ligatureText[..^1] || justifiedLigature.Width != 40 ||
                !plainLigature.HitMap.Cells.SequenceEqual(justifiedLigature.HitMap.Cells))
                throw new Exception("Do not insert a justification gap inside a ligature.");
        }
        finally { graphics.PrepareForReuse(); }
    }

    public static void ContextualEllipsis()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var source = FontFixture.Open("ContextualFitFixture.ttf");
        using var bytes = new MemoryStream();
        source.CopyTo(bytes);
        var face = data.Sources.LoadFace(bytes.ToArray());
        using var font = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "Contextual Fit" }, data, _ => face);
        using var surface = driver.CreateRenderTarget(160, 112);
        var graphics = surface.GetGraphics(app.Render);
        try
        {
            int[] Draw(TextLayout layout)
            {
                graphics.Clear(Color.Transparent);
                graphics.SetColor(Color.White);
                graphics.DrawText(layout, 3, 0);
                return driver.ReadArgb(surface);
            }

            int[] DrawColumn(VerticalTextLayout layout)
            {
                graphics.Clear(Color.Transparent);
                graphics.SetColor(Color.White);
                graphics.DrawText(layout, 3, 0);
                return driver.ReadArgb(surface);
            }

            const float limit = 6;
            if (font.MeasureTextWidth("…") <= limit) throw new Exception("The standalone ellipsis fixture must exceed the line width.");
            foreach (var (prefix, advance) in new[] { ("J", 5f), ("KVW", 4f) })
            {
                string display = prefix + "…";
                var reference = font.LayoutText(display);
                int[] expectedPixels = Draw(reference);
                foreach (bool wrap in new[] { false, true })
                {
                    var trimmed = font.LayoutText(prefix + "Z", limit, wrap, maxLines: 1, trimming: TextTrimming.Ellipsis);
                    var line = trimmed.Lines.Single();
                    if (font.MeasureTextWidth(display) != advance || line.Text != display || line.Length != prefix.Length || trimmed.Width != advance)
                        throw new Exception($"Expected {display} at width {advance}, got '{line.Text}' at width {trimmed.Width} (wrap={wrap}).");
                    if (!expectedPixels.Any(static pixel => pixel != 0) || !Draw(trimmed).SequenceEqual(expectedPixels))
                        throw new Exception($"The truncated layout must draw the same ligature as '{display}'.");
                    for (int offset = 0; offset <= prefix.Length; offset++)
                    {
                        var caret = reference.GetCaretPosition(new(offset));
                        if (trimmed.GetCaretPosition(new(offset)) != caret || trimmed.HitTestCaret(caret.X, 0).Offset != offset)
                            throw new Exception($"Unexpected caret at source offset {offset} for '{display}'.");
                    }
                    if (!trimmed.Selection(0, prefix.Length).SequenceEqual(reference.Selection(0, prefix.Length)) ||
                        trimmed.HitTestCaret(limit, 0).Offset != prefix.Length)
                        throw new Exception($"Selection and hit testing must map only the visible source text in '{display}'.");
                }

                var column = font.LayoutVerticalText(display);
                var trimmedColumn = font.LayoutVerticalText(prefix + "Z", limit, maxColumns: 1, trimming: TextTrimming.Ellipsis);
                if (column.Height != advance || trimmedColumn.Height != advance || trimmedColumn.Layers[0].Lines.Single().End != prefix.Length)
                    throw new Exception($"The vertical layout of '{display}' should retain {prefix.Length} source units at height {advance}. " +
                        $"Reference height {column.Height}, ellipsized height {trimmedColumn.Height}.");
                int[] expectedColumnPixels = DrawColumn(column);
                if (!expectedColumnPixels.Any(static pixel => pixel != 0) || !DrawColumn(trimmedColumn).SequenceEqual(expectedColumnPixels))
                    throw new Exception($"The vertical ellipsis must draw the same combined glyph as '{display}'.");
                for (int offset = 0; offset <= prefix.Length; offset++)
                {
                    var caret = column.GetCaretPosition(new(offset));
                    if (trimmedColumn.GetCaretPosition(new(offset)) != caret || trimmedColumn.HitTestCaret(caret.X, caret.Y).Offset != offset)
                        throw new Exception($"Unexpected vertical caret at source offset {offset} for '{display}'.");
                }
                if (!trimmedColumn.Selection(0, prefix.Length).SequenceEqual(column.Selection(0, prefix.Length)) ||
                    trimmedColumn.HitTestCaret(0, limit).Offset != prefix.Length)
                    throw new Exception($"Vertical selection and hits must stay within the visible source text of '{display}'.");
            }

            var empty = font.LayoutText("LZ", limit, wrap: false, trimming: TextTrimming.Ellipsis);
            if (empty.Width != 0 || empty.Lines.Single().Length != 0 || Draw(empty).Any(static pixel => pixel != 0))
                throw new Exception("The line must stay empty if no contextual ellipsis fits.");
            var wrapped = font.LayoutText("A\nKVWZ", 15, maxLines: 2, trimming: TextTrimming.Ellipsis);
            if (wrapped.Lines[1] is not { Start: 2, Length: 3, Text: "KVW…", Width: 4 })
                throw new Exception("The last wrapped row must retain the complete contextual ligature at its original offset.");
            var hardBreak = font.LayoutText("A\nKV\nWZ", 15, maxLines: 2, trimming: TextTrimming.Ellipsis);
            if (hardBreak.Lines[1] is not { Start: 2, Length: 0, Text: "…" })
                throw new Exception("An ellipsis must not shape with text after a hard break.");
            var limited = font.LayoutBlock("KVWZ", limit, true, 1, TextAlignment.Left, TextTrimming.Ellipsis,
                font.LayoutLineSpacing, visibleLimit: 2);
            if (limited.Lines.Single().Length != 0)
                throw new Exception("Ellipsis fitting must not reveal text outside the visible range.");
            var emptyColumn = font.LayoutVerticalText("LZ", limit, maxColumns: 1, trimming: TextTrimming.Ellipsis);
            if (emptyColumn.Height != 0 || emptyColumn.Layers[0].Lines.Single().End != 0 || DrawColumn(emptyColumn).Any(static pixel => pixel != 0))
                throw new Exception("The column must stay empty if no contextual ellipsis fits.");

            var style = FontStyleDefinition.Parse("""
                {"font":"Contextual Fit","layers":[{"name":"body","size":100},{"name":"outer","size":130}],"layout_layer":"body"}
                """);
            using var layered = new TrueTypeFont(100, 0, style, data, _ => face);
            foreach (var order in new[] { VerticalColumnOrder.LeftToRight, VerticalColumnOrder.RightToLeft })
            {
                var explicitSuffix = layered.LayoutVerticalText("A\nKVW…", order: order);
                var truncated = layered.LayoutVerticalText("A\nKVWZ", 15, maxColumns: 2, order: order, trimming: TextTrimming.Ellipsis);
                if (truncated.Layers[0].Lines[^1].End != 5 || truncated.Height != explicitSuffix.Height ||
                    !truncated.Layers.Zip(explicitSuffix.Layers).All(pair => pair.First.Glyphs.SequenceEqual(pair.Second.Glyphs)))
                    throw new Exception($"Both layers of the last column must shape the retained 'KVW…' together in {order} order.");
                if (!truncated.Selection(2, 5).SequenceEqual(explicitSuffix.Selection(2, 5)) || truncated.Selection(5, 6).Any())
                    throw new Exception("Selection in the final column must use the original document offsets.");

                var disabled = layered.LayoutVerticalText("A\nKVWZ", [new("liga", 0, 2, 1)], 15, maxColumns: 2,
                    order: order, trimming: TextTrimming.Ellipsis);
                if (disabled.Layers[0].Lines[^1].End != 2)
                    throw new Exception("The suffix must respect a ligature disabled at its original source offset.");
            }
        }
        finally { graphics.PrepareForReuse(); }
    }

    public static void BoundedEllipsis()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var font = app.Fonts.Create(20);
        string longLine = new string('甲', 80) + "\U00018E00";
        var clipped = font.LayoutText(longLine, 50, wrap: false, trimming: TextTrimming.Ellipsis);
        if (clipped.Lines.Single().Text != "甲…" || app.Fonts.LoadedDefaultFontCount != 1)
            throw new Exception("An ellipsis must leave distant supplementary fallback glyphs unrequested.");

        float prefixWidth = font.LayoutText("甲…").Width + .01f;
        foreach (string hidden in new[] { "\U00018E00", "👩‍💻", "א" })
        foreach (bool wrap in new[] { false, true })
        foreach (int prefixCount in new[] { 1, 2, 3, 4 })
        {
            string text = new string('甲', prefixCount) + hidden + "甲甲甲甲";
            var line = font.LayoutText(text, prefixWidth, wrap, maxLines: 1, trimming: TextTrimming.Ellipsis).Lines.Single();
            if (line.Text != "甲…" || app.Fonts.LoadedDefaultFontCount != 1)
                throw new Exception($"Probing the hidden {hidden} after {prefixCount} characters loaded a fallback (wrap={wrap}).");
        }
        using (var referenceDriver = new HeadlessGraphicsDriver(new TestHost()))
        using (var reference = new TestApp(referenceDriver))
        using (var referenceFont = reference.Fonts.Create(20))
        {
            foreach (string visible in new[] { "甲\U00018E00", "甲👩‍💻", "甲א" })
            {
                float exactWidth = referenceFont.LayoutText(visible).Width;
                var line = font.LayoutText(visible, exactWidth, false, 1, trimming: TextTrimming.Ellipsis).Lines.Single();
                if (line.Text != visible || line.Width != exactWidth || app.Fonts.LoadedDefaultFontCount <= 1)
                    throw new Exception($"The complete fallback glyphs of {visible} must be retained at their exact width.");
                var trimmed = font.LayoutText(visible, exactWidth - .1f, false, 1, trimming: TextTrimming.Ellipsis).Lines.Single();
                if (!trimmed.Text.EndsWith('…') || trimmed.Width > exactWidth - .1f)
                    throw new Exception($"The fallback probe width of {visible} must match its painted width.");
            }
        }

        const int indent = 17;
        float indentedWidth = font.LayoutText("\u7532\u2026").Width + indent + .01f;
        var indented = font.LayoutBlock("\u7532\u4e59\u4e19", indentedWidth, false, 1, TextAlignment.Left,
            TextTrimming.Ellipsis, font.LayoutLineSpacing, firstIndent: indent).Lines.Single();
        if (indented.Text != "\u7532\u2026" || indented.Fragments[0].X != indent || indented.Width > indentedWidth)
            throw new Exception("Horizontal ellipsis must deduct the first-line indent before choosing the visible text.");

        float width = font.LayoutText("12…").Width + .01f;
        var rtl = font.LayoutText("12" + new string('א', 80), width, wrap: false, trimming: TextTrimming.Ellipsis).Lines.Single();
        if (rtl.Text != "12…" || rtl.Fragments[0].Text != "…" || rtl.HitMap.CaretX(0) <= 0)
            throw new Exception("The original paragraph direction must put the ellipsis on the visual left.");

        string joined = "لا";
        float joinedWidth = font.LayoutText(joined).Width;
        var untrimmed = font.LayoutText(joined, joinedWidth, wrap: false, trimming: TextTrimming.Ellipsis).Lines.Single();
        if (untrimmed.Text != joined || untrimmed.Width != joinedWidth)
            throw new Exception("An overflowing initial glyph must not hide a fitting joined run.");

        string[] rows = font.LayoutText("甲\r\n\r\n乙\u2028", wrap: false).Lines.Select(line => line.Text).ToArray();
        if (!rows.SequenceEqual(new[] { "甲", "", "乙", "" }))
            throw new Exception("Unwrapped hard line ranges must preserve CRLF and empty lines.");

        foreach (bool wrap in new[] { false, true })
        {
            CheckPrefix("ab\n", 1, "a");
            CheckPrefix("ab\n", 2, "ab");
            CheckPrefix("ab\n", 3, "ab", "");
            CheckPrefix("ab\r\n\r\n", 2, "ab");
            CheckPrefix("ab\r\n\r\n", 3, "ab");
            CheckPrefix("ab\r\n\r\n", 4, "ab");
            CheckPrefix("ab\r\n\r\n", 5, "ab", "");
            CheckPrefix("ab\r\n\r\n", 6, "ab", "", "");

            void CheckPrefix(string text, int limit, params string[] expected)
            {
                var block = font.LayoutBlock(text, 100, wrap, int.MaxValue, TextAlignment.Left, TextTrimming.None,
                    font.LayoutLineSpacing, visibleLimit: limit);
                if (!block.Lines.Select(line => line.Text).SequenceEqual(expected))
                    throw new Exception($"Visible prefix {limit} must preserve the expected lines with wrapping {wrap}.");
            }
        }
    }

    public static void NaturalDrawing()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var surface = driver.CreateRenderTarget(260, 250);
        using var font = app.Fonts.Create(18);
        var g = surface.GetGraphics(app.Render);
        try
        {
            g.SetFont(font);
            g.SetColor(Color.Transparent);
            g.DrawString("\U00018E00", 10, 36);
            _ = font.StringHeight("\U00018E00");
            if (driver.ReadArgb(surface).Any(pixel => pixel != 0) || app.Fonts.LoadedDefaultFontCount != 1)
                throw new Exception("Transparent text must skip painting and fallback glyph lookup.");

            const string mixed = "אב A\t甲\r\nA \u2067اب\u2069";
            var natural = font.LayoutText(mixed);
            var dimensions = font.MeasureString(mixed);
            if (!ReferenceEquals(natural, font.LayoutText(mixed, wrap: false)) || font.MeasureTextWidth(mixed) != natural.Width ||
                dimensions.X != MathF.Ceiling(natural.Width) || dimensions.Y != MathF.Ceiling(natural.Height) ||
                font.GetTextHitMap(mixed).Cells.Max(cell => cell.End) > mixed.Length)
                throw new Exception("Natural width and multiline offsets must come from the displayed lines.");
            _ = font.RuneAdvance(new('V'), new System.Text.Rune('A'));
            if (!ReferenceEquals(natural, font.LayoutText(mixed)))
                throw new Exception("Scalar metrics must preserve the cached natural block.");

            g.SetColor(Color.White);
            g.DrawString(mixed, 10, 36);
            var rawPixels = driver.ReadArgb(surface);
            g.Clear(Color.Transparent);
            g.DrawText(natural, 10, 36 - natural.Lines[0].Baseline);
            if (!rawPixels.Any(pixel => pixel != 0) || !driver.ReadArgb(surface).SequenceEqual(rawPixels))
                throw new Exception("Direct and retained rendering must place mixed-direction runs and tabs identically.");

            void PaintRepeatedly()
            {
                for (int i = 0; i < 64; i++)
                {
                    g.DrawString(mixed, 10, 36);
                    g.DrawText(natural, 10, 36 - natural.Lines[0].Baseline);
                }
            }
            long MeasureDraws()
            {
                // Warm the same allocation counters and batch boundary that we measure.
                driver.EndFrame();
                long before = GC.GetAllocatedBytesForCurrentThread();
                PaintRepeatedly();
                return GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Span<long> batches = stackalloc long[20];
            for (int i = 0; i < batches.Length; i++) batches[i] = MeasureDraws();
            foreach (long allocated in batches[^3..])
                if (allocated != 0) throw new Exception($"Warm horizontal drawing allocated {allocated} bytes. Batches: {string.Join(", ", batches.ToArray())}");

            using var data = new FontCache(app.Render);
            using var asset = new EngineResources(app.Resources).NotoSansCjk.Load();
            var face = data.Sources.LoadResidentFace(asset.Value.Bytes, 2);
            var style = new FontStyleDefinition
            {
                Layers = [new() { Size = 28, Spacing = 3, Offset = [2, 3], Inset = 1 }, new() { Size = 18 }]
            };
            using var layered = new TrueTypeFont(18, 0, style, data, _ => face) { ScaleY = 4, LineSpacingOffset = 2 };
            const string hardBreaks = "A\r\n\r\n甲\u2028";
            int coldHeight = layered.StringHeight(hardBreaks);
            var hardLayout = layered.LayoutText(hardBreaks);
            if (hardLayout.Lines.Count != 4 || hardLayout.Lines[1].Length != 0 || hardLayout.Lines[3].Length != 0 ||
                coldHeight != (int)MathF.Ceiling(hardLayout.Height) || layered.StringHeight(hardBreaks) != coldHeight ||
                !ReferenceEquals(hardLayout, layered.LayoutText(hardBreaks)))
                throw new Exception("Cold and retained heights must agree for scaled line spacing and explicit empty lines.");
            const string lines = "A\t甲\n甲\tAV";
            var layout = layered.LayoutText(lines);
            layered.PrecacheText(lines);
            if (data.Atlas.AtlasBytes <= 0 || !ReferenceEquals(layout, layered.LayoutText(lines)))
                throw new Exception("PrecacheText must warm the atlas from the retained layout.");
            Rect bounds = layered.GetRenderBounds(lines);
            Rect first = layered.GetRenderBounds(layout.Lines[0].Text);
            Rect second = layered.GetRenderBounds(layout.Lines[1].Text);
            second.Offset(0, (int)layout.Lines[1].Top);
            if (bounds != first.Union(second) || !layered.GetRenderBounds("").IsEmpty())
                throw new Exception("The bounds of every layer must use the line spacing of the layout layer.");

            g.Clear(Color.Transparent);
            g.SetFont(layered);
            const int x = 12, baseline = 98;
            bounds.Offset(x, baseline);
            g.DrawString(lines, x, baseline);
            bool ink = false;
            var readback = driver.ReadArgb(surface);
            for (int i = 0; i < readback.Length; i++)
            {
                if (readback[i] == 0) continue;
                ink = true;
                if (!bounds.Contains(i % surface.Width, i / surface.Width))
                    throw new Exception("The reported bounds must contain the rasterized glyphs.");
            }
            if (!ink) throw new Exception("Expected the layered multiline sample to render.");
        }
        finally
        {
            g.PrepareForReuse();
        }
    }

    private abstract class BarFont : Font
    {
        public abstract int Advance { get; set; }
        public override int MetricsVersion => HashCode.Combine(base.MetricsVersion, Advance);
        public override int StringWidth(string text) => text.Length * Advance;
        public override void DrawString(DrawingContext g, int x, int y, string text, Color color, FRect clip) =>
            g.FillRect(x, y, g.Font.StringWidth(text), 1);
    }

    private sealed class FieldFont : BarFont
    {
        public override int Advance { get; set; } = 10;
    }

    private sealed class SharedFont : BarFont
    {
        private int[] state = [10];
        public override int Advance { get => state[0]; set => state[0] = value; }

        protected override Font CreateLayoutSnapshot()
        {
            var snapshot = (SharedFont)base.CreateLayoutSnapshot();
            snapshot.state = (int[])state.Clone();
            return snapshot;
        }

        public override void DrawStringMatrix(DrawingContext g, Transform2D matrix, string text, Color color)
        {
            g.FillRect((int)(matrix.M02 - g.TransX), (int)(matrix.M12 - g.TransY),
                (int)(StringWidth(text) * matrix.M00), (int)matrix.M11);
        }
    }
}
