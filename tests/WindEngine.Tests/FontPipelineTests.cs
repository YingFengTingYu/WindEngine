using WindEngine.IO;
using WindEngine.Graphics.Drawing;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Fonts.Sources;
using WindEngine.Resources.Loaders;
using WindEngine.Resources;
using WindEngine.Text;
using WindEngine.Text.Vertical;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Shaping;

internal static class FontPipelineTests
{
    private sealed class FixedWidthFont(FontCatalog catalog = null) : Font(catalog)
    {
        public override int StringWidth(string text) => 10 * text.Length;
    }

    internal static void TextOwnership()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var resources = new ResourceManager();
        const string text = "ภาษาไทย";
        FontFixture.MountTextTables(resources, text, "fre TST");
        using var other = new FontCatalog(app.Render, resources);
        if (app.Fonts.Languages.Resolve("fre").Tags != "FRA " || other.Languages.Resolve("fre").Tags != "TST ")
            throw new Exception("Two catalogs on the same renderer shared a language table.");

        using var regular = new FixedWidthFont(app.Fonts) { Height = 16 };
        using var joined = new FixedWidthFont(other) { Height = 16 };
        using var independent = new FixedWidthFont { Height = 16 };
        using var scope = app.Render.BorrowGraphics();
        var g = scope.Graphics;
        g.WriteColoredString = true;
        foreach (var (font, width) in new[] { (regular, 40), (joined, 50), (independent, 40), (regular, 40) })
        {
            g.Font = font;
            int measured = 0;
            int height = g.GetWordWrappedHeight(50, "ภาษา^ff0000^ไทย", -1, ref measured);
            if (height != 32 || measured != width || font.LayoutText(text, 50).Width != width)
                throw new Exception($"Font dictionary and drawing disagree: {measured}, {height}, expected {width}, 32.");
        }
    }

    internal static void ResidentGeneration()
    {
        using var driver = TestGraphics.Create(new TestHost());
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
        using var surface = driver.CreateRenderTarget(80, 80);
        using var scope = app.Render.BorrowGraphics(surface);
        try { scope.Graphics.DrawText(retained, 0, 0); }
        catch (ObjectDisposedException) { return; }
        throw new Exception("A retained run drew with retired font memory.");
    }

    internal static void PackedFontsShareResidentStorage()
    {
        using var resources = new ResourceManager(name => File.OpenRead(Path.Combine(AppContext.BaseDirectory, name)));
        resources.Register(new FontAssetLoader());
        var package = resources.MountAssetCatalog("engine", "engine.catalog");
        using var faces = new FontFaceStore(new object(), 0, _ => { });
        var descriptor = package.Descriptors.Single(item => item.Id.Name == "NotoSansCjk");
        using var decoded = package.Acquire(descriptor);
        var resource = resources.Get<FontAsset>(descriptor.Id);
        ReadOnlyMemory<byte> original;
        byte[] digest;
        FontFace face;
        using (var first = resource.Load())
        {
            original = first.Value.Bytes;
            if (!NativeResidentBuffer.TryGetOwner(original, out var owner, out int start, out int length, out _) ||
                start != 0 || length != original.Length || owner.Length != original.Length)
                throw new Exception("The bundled font was not decoded directly into resident storage.");

            digest = SHA256.HashData(decoded.Bytes.Span);
            if (!SHA256.HashData(original.Span).AsSpan().SequenceEqual(digest))
                throw new Exception("The resident decoder changed the font contents.");
            face = faces.LoadResidentFace(original, 2);
            using (var second = resource.Load())
            {
                if (!second.Value.Bytes.Equals(original) || faces.LoadResidentFace(second.Value.Bytes, 2) != face ||
                    faces.FontByteCount != original.Length)
                    throw new Exception("Font leases did not share their decoded storage.");
                first.Dispose();
                if (face.IsDisposed || !SHA256.HashData(second.Value.Bytes.Span).AsSpan().SequenceEqual(digest))
                    throw new Exception("The active font lease lost its backing storage.");
            }
        }

        if (!face.IsDisposed || faces.FontByteCount != 0)
            throw new Exception("Releasing the last resource lease kept the resident font alive.");
        try
        {
            _ = original.Span[0];
            throw new Exception("A stale font view remained readable.");
        }
        catch (ObjectDisposedException) { }

        using var reloaded = resource.Load();
        if (reloaded.Value.Bytes.Equals(original) || !SHA256.HashData(reloaded.Value.Bytes.Span).AsSpan().SequenceEqual(digest) ||
            faces.LoadResidentFace(reloaded.Value.Bytes, 2).IsDisposed)
            throw new Exception("The resource did not reload into fresh backing storage.");
    }

    internal static void RetainedEviction()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var cache = new FontCache(app.Render, metricCapacity: 2);
        using var fixture = FontFixture.Open("UprightCaretFixture.ttf");
        using var bytes = new MemoryStream();
        fixture.CopyTo(bytes);
        var face = cache.Sources.LoadFace(bytes.ToArray());
        using var font = new TrueTypeFont(32, 0, null, cache, _ => face);
        var rows = font.LayoutText("AB");
        var columns = font.LayoutVerticalText("AB");
        using var surface = driver.CreateRenderTarget(200, 128);
        int[] Paint()
        {
            using var scope = app.Render.BorrowGraphics(surface);
            var graphics = scope.Graphics;
            graphics.Clear(Color.Transparent);
            graphics.SetColor(Color.White);
            graphics.DrawText(rows, 0, 0);
            graphics.DrawText(columns, 90, 0);
            return driver.ReadArgb(surface);
        }

        var before = Paint();
        if (!before.Any(pixel => pixel != 0)) throw new Exception("Expected visible fixture ink.");
        Parallel.For(0, FontCache.RunCapacity + 8, i =>
        {
            cache.Metrics.Get(face, face.FindGlyph('A'), 20 + i);
            cache.GetRun([face], 20 + i, 0, false).Shape("AB", 0, true);
        });
        if (cache.Metrics.Count > 2 || !cache.Atlas.RetireAtlas(cache.Atlas.OldestAtlas) || cache.Atlas.AtlasBytes != 0)
            throw new Exception("Cache capacity or atlas retirement failed.");
        if (!Paint().SequenceEqual(before)) throw new Exception("A retained glyph changed after eviction.");
    }

    internal static void RunIsolation()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var cache = new FontCache(app.Render);
        using var fixture = FontFixture.Open("UprightCaretFixture.ttf");
        using var bytes = new MemoryStream();
        fixture.CopyTo(bytes);
        var face = cache.Sources.LoadFace(bytes.ToArray());
        var features = new Dictionary<string, bool> { ["liga"] = false };
        var frozen = FontFeatureSettings.Create(null, features);
        var run = cache.GetRun([face], 40, 0, false, features: frozen);
        features["liga"] = true;
        var changed = cache.GetRun([face], 40, 0, false, features: FontFeatureSettings.Create(null, features));
        var lazy = new FontFallbackChain(_ => face, _ => face);
        var full = cache.GetRun([face], 40, 0, false, fallbacks: lazy);
        if (run == changed || run.Features.Value("liga") != false || full.ForMeasurement() == full ||
            full.ForMeasurement(vertical: true) != full || full.ForMeasurement() != full.ForMeasurement())
            throw new Exception("Shaping caches mixed request settings or fallback sources.");
        var shape = run.Shape("AB", 0, true);
        if (shape.Glyphs != run.Shape("AB", 0, true).Glyphs || shape.Glyphs == changed.Shape("AB", 0, true).Glyphs)
            throw new Exception("Unexpected shaped array sharing.");
    }

    internal static void ConcurrentLayouts()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var font = app.Fonts.Create(20);
        const string text = "甲乙丙丁戊ABC אבג";
        int[] limits = [48, 84, 112];
        var rows = limits.Select(limit => font.LayoutText(text, limit)).ToArray();
        var columns = limits.Select(limit => font.LayoutVerticalText(text, limit)).ToArray();
        Parallel.For(0, 180, i =>
        {
            int n = i % limits.Length;
            var horizontal = font.LayoutText(text, limits[n]);
            var vertical = font.LayoutVerticalText(text, limits[n]);
            var caret = new TextCaret(i % text.Length, i % 2 == 0 ? TextAffinity.Downstream : TextAffinity.Upstream);
            var h = horizontal.GetCaretPosition(caret);
            var v = vertical.GetCaretPosition(caret);
            var expectedH = rows[n].GetCaretPosition(caret);
            var expectedV = columns[n].GetCaretPosition(caret);
            if (h.X != expectedH.X || h.Y != expectedH.Y || v.X != expectedV.X || v.Y != expectedV.Y ||
                horizontal.Lines.Count != rows[n].Lines.Count || vertical.Width != columns[n].Width)
                throw new Exception("Published layout does not match its cache key.");
        });
    }

    internal static void RetainedPaint()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var font = app.Fonts.Create(24, stroke: 1);
        using var surface = driver.CreateRenderTarget(320, 210);
        const string text = "骨令 👋";
        var rows = font.LayoutText(text);
        var columns = font.LayoutVerticalText(text);
        int[] Paint()
        {
            using var scope = app.Render.BorrowGraphics(surface);
            var graphics = scope.Graphics;
            graphics.Clear(Color.Transparent);
            graphics.SetColor(new Color(75, 190, 230, 200));
            graphics.DrawText(rows, 8, 8);
            graphics.DrawText(columns, 200, 8);
            return driver.ReadArgb(surface);
        }
        var before = Paint();
        app.Fonts.SetCulture("ja-JP");
        font.ScaleX = 2;
        font.ScaleY = .75f;
        font.EnableLayer(0, false);
        app.Fonts.AtlasBudgetBytes = 0;
        app.Fonts.TrimAtlasCache();
        if (app.Fonts.AtlasBytes != 0 || !before.Any(pixel => pixel != 0) || !before.SequenceEqual(Paint()))
            throw new Exception("Drawing a retained layout picked up new font state.");
    }

    internal static void Profile()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var font = app.Fonts.Create(22, stroke: 1);
        using var surface = driver.CreateRenderTarget(512, 256);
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
                pixels.AppendData(MemoryMarshal.AsBytes(driver.ReadArgb(surface).AsSpan()));
            }
        }
        Console.WriteLine($"geometry {Convert.ToHexString(SHA256.HashData(geometry.ToArray()))}");
        Console.WriteLine($"pixels {Convert.ToHexString(pixels.GetHashAndReset())}");
        Console.WriteLine($"atlas {app.Fonts.AtlasBytes} bytes");
        ProfileGlyphs(app);
        Measure("cached", 100000, () => font.LayoutText(sample, 121));
        Measure("vertical", 100000, () => font.LayoutVerticalText(sample, 109));
        Measure("wrap", 500, () => { font.LayoutText(sample, 121); font.LayoutText(sample, 155); });
        var retained = font.LayoutText(sample, 121);
        Measure("paint", 200, () => g.DrawText(retained, 4, 4));
        font.LayoutCachingEnabled = false;
        Measure("uncached", 50, () => font.LayoutText(sample, 121));
    }

    private static void ProfileGlyphs(TestApp app)
    {
        using var data = new FontCache(app.Render);
        using var cjk = new EngineResources(app.Resources).NotoSansCjk.Load();
        using var emoji = new EngineResources(app.Resources).NotoColorEmoji.Load();
        var sources = new List<FontFace> { data.Sources.LoadResidentFace(cjk.Value.Bytes, 2) };
        foreach (string script in new[] { "Arabic", "Hebrew", "Devanagari", "Bengali", "Myanmar", "Thai" })
        {
            using var source = FontFixture.Open($"NotoSans{script}-Regular.ttf");
            using var bytes = new MemoryStream();
            source.CopyTo(bytes);
            sources.Add(data.Sources.LoadFace(bytes.ToArray()));
        }
        sources.Add(data.Sources.LoadResidentFace(emoji.Value.Bytes));
        var run = data.GetRun(sources.ToArray(), 44, 0, false);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int count = 0;
        foreach (string value in new[] { "AV（骨）😀 한글", "سلام אבג", "कर्म বাংলা မြန်မာ ภาษาไทย" })
        {
            Write(run.Shape(value, 0, false).Glyphs);
            Write(run.Columns.Vertical(value, 110, 0, 8, VerticalColumnOrder.RightToLeft, TextTrimming.None, false).Glyphs);
        }
        Console.WriteLine($"glyphs {count} {Convert.ToHexString(SHA256.HashData(stream.ToArray()))}");

        void Write(GlyphPosition[] positions)
        {
            writer.Write(positions.Length);
            count += positions.Length;
            foreach (var glyph in positions)
            {
                var metrics = glyph.Entry.Metrics;
                writer.Write(sources.IndexOf(metrics.Face));
                writer.Write(metrics.GlyphId);
                writer.Write(metrics.Advance);
                writer.Write(metrics.X);
                writer.Write(metrics.Y);
                writer.Write(metrics.Width);
                writer.Write(metrics.Height);
                writer.Write(glyph.X);
                writer.Write(glyph.Y);
                writer.Write(glyph.Source);
                writer.Write(glyph.SourceEnd);
                writer.Write(glyph.Clockwise);
            }
        }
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
