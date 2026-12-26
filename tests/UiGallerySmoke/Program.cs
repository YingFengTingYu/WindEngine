using System.Diagnostics;
using WindEngine;
using WindEngine.App;
using WindEngine.Diagnostics;
using WindEngine.Input;
using WindEngine.Resources;
using WindEngine.Audio.Devices;
using WindEngine.Samples.UiGallery;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Geometry;

var courses = GalleryCatalog.CourseOrder;
Require(courses.Length == GalleryCatalog.Demos.Length && courses.DistinctBy(item => item.Id).Count() == courses.Length,
    "The navigation order must contain every course exactly once.");
foreach (var course in courses)
{
    var lab = GraphicsLab.All.SingleOrDefault(item => item.Id == course.Id);
    var parts = LessonSections.Parse(course, lab);
    Require(parts.Count > 0 && parts.All(item => item.Blocks.Count > 0), course.Id);
    var sources = parts.SelectMany(item => item.Blocks).Select(block => block.Sample?.Snippet ?? block.Source)
        .Where(item => item != null).ToArray();
    Require(sources.Length == course.Snippets.Length && course.Snippets.All(sources.Contains), $"Source list for {course.Id}");
}
Console.WriteLine($"{courses.Length} lessons, {courses.Count(item => item.Lesson.HasPreview)} previews, " +
    $"{GraphicsLab.All.Sum(lab => lab.Examples.Length)} drawing examples.");
if (!OperatingSystem.IsWindows()) return;

Run(1280, 720, courses.Select(course => course.Id));
Run(390, 844, ["start-2d", "graphics-images", "graphics-clipping", "buttons", "viewport", "resource-delivery", "effects", "development"]);

void Run(int width, int height, IEnumerable<string> lessons)
{
    using var driver = TestGraphics.Create(new TestHost(width, height));
    var audio = new Output();
    using var app = new GalleryApp(new AppHostServices(driver, new EmptyInput(), new TestRegistry(), _ => { }) { Audio = audio },
        frameLimit: int.MaxValue);
    app.Resize(width, height, width, height);
    app.Initialize();
    void Frame() => app.Tick(TimeSpan.FromSeconds(1d / 60));
    Frame();
    var view = app.UI.ScreenRoot.RootNode.EnumerateDepthFirst().OfType<GalleryView>().Single();
    Capture("home");
    var search = view.EnumerateDepthFirst().OfType<UiTextInputNode>().Single();
    search.SetText("CaptureResidency", true);
    Frame();
    Require(view.EnumerateDepthFirst().OfType<UiButtonNode>().Single(button => button.Text == "图集、分包与交付").Visible,
        "Search must include the lesson body");
    search.SetText("", true);
    var liveOnly = view.EnumerateDepthFirst().OfType<UiButtonNode>().Single(button => button.Text == "只看演示");
    liveOnly.Activated(new(app.UI.ScreenInputRouter, liveOnly));
    Frame();
    var catalog = search.Parent.EnumerateDepthFirst().OfType<UiButtonNode>()
        .Where(button => button.Parent is not UiExpanderNode).ToArray();
    foreach (var course in courses)
        Require(catalog.Single(button => button.Text == course.Title).Visible == course.Lesson.HasPreview, $"Filter {course.Id}");
    liveOnly.Activated(new(app.UI.ScreenInputRouter, liveOnly));
    Frame();
    foreach (string id in lessons)
    {
        var course = GalleryCatalog.Find(id);
        long start = Stopwatch.GetTimestamp();
        app.RequestDemo(id);
        Frame();
        Console.WriteLine($"{width} {id} {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms");
        Require((view.Preview != null) == course.Lesson.HasPreview, $"Missing or stale preview on {id}");
        Require(view.EnumerateDepthFirst().OfType<UiLabelNode>().Any(label => label.Text == course.Title), $"Title for {id}");
        if (id == "platform-vita")
        {
            var steps = view.EnumerateDepthFirst().OfType<UiExpanderNode>().ToArray();
            var overview = steps.Single(step => step.Header.AccessibleName.EndsWith("平台功能速查"));
            var records = steps.Single(step => step.Header.AccessibleName.Contains("平台验证记录"));
            overview.IsExpanded = true;
            Frame();
            var link = overview.Content.EnumerateDepthFirst().OfType<UiMarkdownNode>().First();
            link.LinkActivated("#平台验证记录");
            Frame();
            Require(records.IsExpanded && records.LocalToRoot(UiPoint.Zero).Y < height, "Anchor in a collapsed section");
        }
        if (view.Preview is { } preview)
        {
            Require(preview.Content.Children.Count == 1 && !preview.Error.Visible, $"Build {id}");
            var origin = preview.Panel.LocalToRoot(UiPoint.Zero);
            Require(origin.X >= 0 && origin.X + preview.Panel.Bounds.Width <= width && origin.Y < height, $"Layout {id}");
            if (preview.Lab is { } lab)
            {
                var picker = view.EnumerateDepthFirst().OfType<UiComboBoxNode>().Single();
                for (int index = 1; index < lab.Examples.Length; index++)
                {
                    picker.SelectedIndex = index;
                    Frame();
                    Require(view.ExampleIndex == index && preview.Content.Children.Count == 1 && !preview.Error.Visible, $"Switch {id} {index}");
                    if (lab.Examples[index].Snippet.Name == "PushMask")
                    {
                        var slider = preview.Content.EnumerateDepthFirst().OfType<UiSliderNode>().Single();
                        slider.Value = 75;
                        Frame();
                        Require(!preview.Error.Visible, "Move the masked spotlight");
                        Capture("graphics-clipping");
                    }
                }
            }
            void Click(string text)
            {
                var button = preview.Content.EnumerateDepthFirst().OfType<UiButtonNode>().Single(item => item.Text == text);
                app.Loop.Post(() => button.Activated(new(app.UI.ScreenInputRouter, button)));
                Frame();
            }
            if (id == "audio-spatial")
            {
                Click("试听");
                var position = preview.Content.EnumerateDepthFirst().OfType<UiSliderNode>().First();
                position.Value = -3;
                Require(audio.LouderOnLeft(), "Expected spatial panning to the left");
                position.Value = 3;
                Require(!audio.LouderOnLeft(), "Expected spatial panning to the right");
                Click("停止");
            }
            if (id == "resource-delivery")
            {
                string Label() => preview.Content.EnumerateDepthFirst().OfType<UiLabelNode>()
                    .Single(node => node.Text.StartsWith("租约 ")).Text;
                app.Resources.DiagnosticsLevel = ResourceDiagnosticsLevel.Detailed;
                var first = app.Resources.CaptureResidency("ui.gallery").Single(item => item.Id.Name == "Beacon");
                Click("借用一份");
                var second = app.Resources.CaptureResidency("ui.gallery").Single(item => item.Id.Name == "Beacon");
                Require(Label().Contains("上次加载") && second.LeaseCount == 2 && second.Statistics.LoadCount == first.Statistics.LoadCount &&
                    second.Statistics.ReuseCount == first.Statistics.ReuseCount + 1, "Second lease should reuse the image");
                Click("归还一份");
                Click("归还一份");
                var released = app.Resources.CaptureResidency("ui.gallery").Single(item => item.Id.Name == "Beacon");
                Require(!released.IsLoaded && released.ResidentTextureBytes == 0 &&
                    released.Statistics.UnloadCount == first.Statistics.UnloadCount + 1, "Last lease should unload the image");
                app.Resources.DiagnosticsLevel = ResourceDiagnosticsLevel.Basic;
                Click("借用一份");
                Require(Label().Contains("加载 1") && !Label().Contains(" ms"), "Basic should only show counts");
                app.Resources.DiagnosticsLevel = ResourceDiagnosticsLevel.Off;
                Click("归还一份");
                Require(Label().Contains("统计已关闭") && !Label().Contains(" ms"), "Off should hide timings");
            }
            if (id == "async")
            {
                Click("开始加载");
                Click("取消并清空");
                Click("开始加载");
            }
            if (id == "text")
            {
                var tabs = preview.Content.EnumerateDepthFirst().OfType<UiTabViewNode>().Single();
                for (int i = 1; i < 4; i++)
                {
                    tabs.SelectTab(i);
                    Frame();
                    Require(tabs.SelectedPage.Children.Count == 1, $"Text sample {i}");
                }
            }
            if (id == "start-2d")
            {
                var guide = preview.Guide;
                guide.Activated(new(app.UI.ScreenInputRouter, guide));
                Frame();
                var source = view.EnumerateDepthFirst().OfType<UiExpanderNode>().First(node => node.Header.AccessibleName.StartsWith("源码"));
                source.IsExpanded = true;
                Frame();
                Require(source.Content.Children.Count > 0, "Lazy code expansion");
            }
        }
        if (id is "effects" or "start-2d" or "viewport" or "buttons" or "development") Capture(id);
    }
    app.RequestDemo(GalleryCatalog.HomeId);
    Frame();
    Require(view.Preview == null, "Stale preview on home");
    Require(app.Audio.MusicVolume == 1, "Mixer settings leaked");
    foreach (string package in new[] { "ui.gallery", "ui.gallery.media", "ui.gallery.models", "ui.gallery.spine" })
        Require(app.Resources.CaptureResidency(package).All(item => item.LeaseCount == 0), $"Leaked resource in {package}");

    var level = app.Resources.DiagnosticsLevel;
    void Press(KeyCode key)
    {
        app.Input.Dispatch(InputEvent.Keyboard(new InputKeyboardState([key])));
        app.Input.Dispatch(InputEvent.Keyboard(new InputKeyboardState([key])));
        app.Input.Dispatch(InputEvent.Keyboard(InputKeyboardState.Empty));
        Frame();
    }
    Press(KeyCode.F8);
    Require(app.Diagnostics.Page == DiagnosticsPage.Overview && app.Diagnostics.Count == 1, "Hold F8 to open only once");
    Press(KeyCode.F9);
    Require(app.Diagnostics.Page == DiagnosticsPage.Resources && app.Diagnostics.Baseline != null, "Record baseline");
    Press(KeyCode.F9);
    Require(app.Diagnostics.Baseline == null, "Clear baseline");
    Press(KeyCode.F8);
    Press(KeyCode.F8);
    Require(app.Diagnostics.Page == DiagnosticsPage.Leases, "Cycle through delivery and leases");
    Press(KeyCode.F8);
    Require(app.Diagnostics.Page == DiagnosticsPage.Audio, "Cycle through audio before closing");
    Press(KeyCode.F8);
    Require(!app.Diagnostics.Enabled && app.Resources.DiagnosticsLevel == level, "Restore diagnostics level on close");

    void Capture(string id)
    {
        if (args.Length == 0) return;
        Directory.CreateDirectory(args[0]);
        byte[] pixels = new byte[width * height * 4];
        driver.CopyFrameRgba(pixels);
        using var file = File.Create(Path.Combine(args[0], $"{width}-{id}.png"));
        new StbImageWriteSharp.ImageWriter().WritePng(pixels, width, height, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, file);
    }
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

sealed class Output : IAudioDevice
{
    private readonly HashSet<IPcmSource> sources = [];
    public AudioFormat MixFormat => new(44100, 2);

    public bool LouderOnLeft()
    {
        var mix = new float[4096];
        foreach (var source in sources) source.MixInto(mix, mix.Length / 2);
        double left = 0, right = 0;
        for (int i = 0; i < mix.Length; i += 2)
        {
            left += Math.Abs(mix[i]);
            right += Math.Abs(mix[i + 1]);
        }
        if (left == right) throw new InvalidOperationException("Silent or centered mix");
        return left > right;
    }

    public void RegisterSource(IPcmSource source, AudioBus bus) => sources.Add(source);
    public void UnregisterSource(IPcmSource source, AudioBus bus) => sources.Remove(source);
    public void WithAudioLock(AudioBus bus, Action action) => action();
    public bool TryWithAudioLock(AudioBus bus, Action action) { action(); return true; }
    public void DiscardBufferedAudio(AudioBus bus) { }
    public void PumpAudio() { }
}
