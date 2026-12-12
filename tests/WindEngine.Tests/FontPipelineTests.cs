using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WindEngine;
using WindEngine.Resources;

internal static class FontPipelineTests
{
    internal static void ResidentGeneration()
    {
        using var driver = new SoftwareGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var cache = new FontCache(app.Render);
        using var fixture = FontFixture.Open("UprightCaretFixture.ttf");
        using var buffer = new NativeResidentBuffer(checked((int)fixture.Length));
        fixture.ReadExactly(buffer.GetSpan());
        FontFace next = null;
        buffer.Invalidated += Reload;
        void Reload(NativeResidentBuffer owner) => next = cache.Sources.LoadResidentFace(owner.Memory);
        var first = cache.Sources.LoadResidentFace(buffer.Memory);
        using var font = new TrueTypeFont(22, 0, null, cache, _ => first);
        var retained = font.LayoutText("A");
        var copy = cache.Sources.LoadFace(buffer.GetSpan());
        if (copy != cache.Sources.LoadFace(buffer.GetSpan()) || copy == first) throw new Exception("Invalid font ownership.");
        buffer.InvalidateContents();
        buffer.Invalidated -= Reload;
        if (!first.IsDisposed || font.IsValid || next == first || next.IsDisposed || copy.IsDisposed ||
            cache.Sources.Count != 2 || cache.Sources.FontByteCount != 2 * buffer.Length)
            throw new Exception("Expected one owned copy and the new resident generation.");
        using var surface = (MemoryImage)driver.CreateImage(80, 80);
        using var scope = app.Render.BorrowGraphics(surface);
        try { scope.Graphics.DrawText(retained, 0, 0); }
        catch (ObjectDisposedException) { return; }
        throw new Exception("A retained run drew with retired font memory.");
    }

    internal static void Profile()
    {
        using var driver = new SoftwareGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var font = app.Fonts.Create(22, stroke: 1);
        using var surface = (MemoryImage)driver.CreateImage(512, 256);
        using var scope = app.Render.BorrowGraphics(surface);
        var g = scope.Graphics;
        g.SetColor(Color.White);
        using var geometry = new MemoryStream();
        using var writer = new BinaryWriter(geometry);
        using var pixels = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        const string sample = "骨直令 ffi e\u0301\t한글 אבג العربية 12\n😀 🇨🇳";
        foreach (string culture in new[] { "zh-CN", "ja-JP", "ko-KR" })
        {
            app.Fonts.SetCulture(culture);
            foreach (string text in new[] { sample, "कर्म தமிழ் မြန်မာ ภาษาไทย", "甲（乙）A\u200bB\u00adC\r\n👨‍👩‍👧‍👦" })
            {
                var rows = font.LayoutText(text, 121, maxLines: 3, trimming: TextTrimming.Ellipsis);
                var columns = font.LayoutVerticalText(text, 109, 4, trimming: TextTrimming.Ellipsis);
                writer.Write(rows.Width);
                writer.Write(rows.Height);
                foreach (var line in rows.Lines)
                {
                    writer.Write(line.Start);
                    writer.Write(line.Length);
                    writer.Write(line.Text);
                    writer.Write(line.Width);
                    writer.Write(line.Baseline);
                    foreach (var cell in line.HitMap.Cells)
                    {
                        writer.Write(cell.Start);
                        writer.Write(cell.End);
                        writer.Write(cell.Left);
                        writer.Write(cell.Right);
                    }
                }
                writer.Write(columns.Width);
                writer.Write(columns.Height);
                foreach (var glyph in columns.Layers[0].Glyphs)
                {
                    writer.Write(glyph.Source);
                    writer.Write(glyph.X);
                    writer.Write(glyph.Y);
                    writer.Write(glyph.Clockwise);
                }
                for (int i = 0; i <= text.Length; i++)
                {
                    var h = rows.GetCaretPosition(new(i));
                    var v = columns.GetCaretPosition(new(i));
                    writer.Write(h.X);
                    writer.Write(h.Y);
                    writer.Write(v.X);
                    writer.Write(v.Y);
                    writer.Write(rows.HitTestCaret(h.X, h.Y).Offset);
                    writer.Write(columns.HitTestCaret(v.X, v.Y).Offset);
                }
                foreach (var rect in rows.Selection(1, text.Length).Concat(columns.Selection(1, text.Length)))
                {
                    writer.Write(rect.X);
                    writer.Write(rect.Y);
                    writer.Write(rect.Width);
                    writer.Write(rect.Height);
                }
                g.Clear(Color.Transparent);
                g.DrawText(rows, 4, 4);
                g.DrawText(columns, 220, 4);
                pixels.AppendData(MemoryMarshal.AsBytes(surface.Bits.AsSpan()));
            }
        }
        Console.WriteLine($"geometry {Convert.ToHexString(SHA256.HashData(geometry.ToArray()))}");
        Console.WriteLine($"pixels {Convert.ToHexString(pixels.GetHashAndReset())}");
        Console.WriteLine($"atlas {app.Fonts.AtlasBytes} bytes");
        Measure("cached", 100000, () => font.LayoutText(sample, 121));
        Measure("vertical", 100000, () => font.LayoutVerticalText(sample, 109));
        Measure("wrap", 500, () => { font.LayoutText(sample, 121); font.LayoutText(sample, 155); });
        var retained = font.LayoutText(sample, 121);
        Measure("paint", 200, () => g.DrawText(retained, 4, 4));
    }

    private static void Measure(string name, int count, Action run)
    {
        for (int i = 0; i < count / 5; i++) run();
        long start = Stopwatch.GetTimestamp();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < count; i++) run();
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Console.WriteLine($"{name} x{count} {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F2} ms {bytes} B");
    }
}
