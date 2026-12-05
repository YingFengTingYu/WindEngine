using WindEngine;

internal static class TextLayoutTests
{
    public static void SharedLayout()
    {
        using var driver = new SoftwareGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var font = app.Fonts.Create(20);
        void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
        foreach (string delimiter in new[] { "\n", "\r", "\r\n", "\u2028" })
        {
            var lines = font.LayoutText("A" + delimiter + delimiter + "A" + delimiter).Lines;
            Check(lines.Count == 4 && lines[1].Text == "" && lines[3].Text == "", "Explicit empty lines must survive.");
            Check(lines[2].Start == 1 + 2 * delimiter.Length, "Offsets must refer to unnormalized input.");
            Check(font.StringHeight("A" + delimiter + "A") > font.StringHeight("A"), "Multiline block height.");
        }
        string paragraph = "中文标点，和中文标点。";
        int width = font.StringWidth("中文标点");
        var layout = font.LayoutText(paragraph, width);
        Check(layout.Lines.Count > 1 && layout.Lines.All(row => !row.Text.StartsWith('，') && !row.Text.StartsWith('。')), "CJK punctuation.");
        Check(font.GetWordWrappedSubStrings(paragraph, new Rect(0, 0, width, 10)).Strings.SequenceEqual(layout.Lines.Select(row => row.Text)), "Legacy wrapping must agree.");
        using var surface = driver.CreateImage(200, 100);
        var g = surface.GetGraphics(app.Render);
        g.SetFont(font);
        int maxWidth = 0, tail = 0, breaks = 0;
        g.WriteWordWrapped(new(0, 0, width, 100), "^FF0000^" + paragraph, -1, -1, ref maxWidth, -1, ref tail, ref breaks, false);
        Check(breaks + 1 == layout.Lines.Count && maxWidth == (int)Math.Ceiling(layout.Width), "Color tags and Graphics metrics.");
        var truncated = font.LayoutText("A👩‍👩‍👦BCD", font.StringWidth("A…"), false, 1, trimming: TextTrimming.Ellipsis);
        Check(truncated.Lines.Single().Text == "A…", "Ellipsis must fit without splitting an emoji.");
        Check(font.LayoutText("ABC", 0, false, 1, trimming: TextTrimming.Ellipsis).Lines[0].Text.Length == 0, "No room even for ellipsis.");
        var justified = font.LayoutText("中文标题标题", width + 3, alignment: TextAlignment.Justify);
        Check(justified.Lines[0].Fragments.Count > 1 && justified.Lines[0].Width == width + 3 && justified.Lines[^1].Fragments.Count == 1, "Justify only soft lines.");
        g.PrepareForReuse();
    }
}
