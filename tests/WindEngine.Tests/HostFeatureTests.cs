using System.Globalization;
using WindEngine;
using WindEngine.UI;

internal static class HostFeatureTests
{
    private sealed class Source : IInputSource
    {
        public InputGamePadFrame Frame;
        public int? MaximumTouchCount => 0;
        public bool SupportsOrderedInput => true;
        public InputGamePadState GetGamePadState() => Frame[0];
        public InputGamePadFrame GetGamePads() => Frame;
        public InputKeyboardState GetKeyboardState() => InputKeyboardState.Empty;
        public InputMouseState GetMouseState() => default;
        public IReadOnlyList<InputTouch> GetTouchState() => Array.Empty<InputTouch>();
        public void SetTouchDisplaySize(int width, int height) { }
    }

    private sealed class HostApp(AppHostServices services) : App(services)
    {
        protected override void OnDraw(Graphics graphics, double interpolation) { }
    }

    private sealed class Speaker : IAccessibilityOutput
    {
        public List<string> Messages { get; } = [];
        public int Stops;
        public bool Disposed;
        public AccessibilityOutputState State => AccessibilityOutputState.Ready;
        public void Configure(AccessibilitySpeechSettings settings) { }
        public void Speak(string text, bool interrupt) => Messages.Add(text);
        public void Stop() => Stops++;
        public void Dispose() => Disposed = true;
    }

    private static HostApp Create(Source input, SpeechPlatform speech, Func<string> systemLanguage = null) => new(new AppHostServices(
        new SoftwareGraphicsDriver(new TestHost()), input, new TestRegistry(), _ => { }, null)
    {
        Speech = speech,
        SystemLanguageProvider = systemLanguage
    });

    public static void SystemLanguage()
    {
        string language = " zh_Hant_HK ";
        using var app = Create(new Source(), SpeechPlatform.Unavailable, () => language);
        Check(app.GetSystemLanguage() == "zh-Hant-HK");
        app.Localization.SetCulture("ja-JP");
        Check(app.GetSystemLanguage() == "zh-Hant-HK");
        language = "en-GB";
        Check(app.GetSystemLanguage() == "en-GB");
        language = " ";
        Check(app.GetSystemLanguage() == "und");
    }

    public static void Gamepads()
    {
        var source = new Source();
        using var app = Create(source, SpeechPlatform.Unavailable);
        app.Initialize();
        var interval = TimeSpan.FromMilliseconds(17);
        int polls = 0;
        InputGamePadFrame last = default;
        app.Input.GamepadsPolled += frame => { polls++; last = frame; };
        void Set(int slot, int id) => source.Frame[slot] = new(id, InputGamePadButtons.A, new(id / 100f, 0));
        for (int i = 0; i < 4; i++) Set(i, i + 11);
        app.Input.Poll(interval);
        for (int i = 0; i < 4; i++) Check(last[i].DeviceId == 11 + i && last[i].Buttons == InputGamePadButtons.A);
        Set(0, 14); Set(1, 13); Set(2, 11); source.Frame[3] = default;
        app.Input.Poll(interval);
        Check(last[0].DeviceId == 11 && !last[1].IsConnected && last[2].DeviceId == 13 && last[3].DeviceId == 14);
        Set(3, 14);
        app.Input.Poll(interval);
        Check(!last[1].IsConnected);
        Set(3, 24);
        app.Input.Poll(interval);
        Check(last[1].DeviceId == 24 && app.Input.Gamepads[3].DeviceId == 14);
        for (int i = 0; i < 512; i++) app.Input.Poll(interval);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4096; i++) app.Input.Poll(interval);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Console.WriteLine($"Four-pad ordered input dispatch with subscriber: {bytes} B, 512 warmup, 4096 samples, thread {Environment.CurrentManagedThreadId}.");
        Check(bytes == 0 && polls == 4612);
        app.Input.Reset();
        for (int i = 0; i < 4; i++) Check(!app.Input.Gamepads[i].IsConnected);
    }

    public static void Narration()
    {
        var speaker = new Speaker();
        var speech = SpeechPlatform.Unavailable with { Open = () => speaker };
        using var app = Create(new Source(), speech);
        app.Initialize();
        app.Resize(32, 32, 32, 32);
        var panel = new UiPanelNode();
        var toggle = panel.Add(new UiToggleNode { AccessibleName = "朗读" });
        var field = panel.Add(new UiTextInputNode { AccessibleName = "密码", PasswordChar = '*', Text = "secret" });
        var root = new UiRoot(panel);
        app.UI.AddRoot(root);
        root.InputRouter.SetFocus(toggle);
        void Tick() => app.Tick(TimeSpan.FromMilliseconds(35));
        Tick();
        Check(speaker.Messages.Count == 0);
        app.Narration.Configure(true, new("zh-CN", 80, 0));
        Tick(); Tick();
        Check(speaker.Messages.SequenceEqual(["朗读 未选中"]));
        toggle.SetChecked(true);
        Tick();
        Check(speaker.Messages[^1] == "朗读 已选中");
        root.InputRouter.SetFocus(field);
        Tick();
        Check(speaker.Messages[^1] == "密码");
        app.SetActive(false);
        Check(speaker.Stops > 0);
        app.Narration.Repeat();
        Check(speaker.Messages.Count == 3);
        app.Narration.Configure(false, default);
        Check(speaker.Disposed);
    }

    public static void LocalizedSliderNarration()
    {
        var speaker = new Speaker();
        var speech = SpeechPlatform.Unavailable with { Open = () => speaker };
        using var app = Create(new Source(), speech);
        app.Initialize();
        app.Resize(32, 32, 32, 32);
        app.Localization.SetCulture("en-US");

        var panel = new UiPanelNode();
        var slider = panel.Add(new UiSliderNode { AccessibleName = "Volume", Value = 0.5 });
        var root = new UiRoot(panel);
        app.UI.AddRoot(root);
        root.InputRouter.SetFocus(slider);
        app.Narration.Configure(true, new("en-US", 80, 0));
        app.Tick(TimeSpan.FromMilliseconds(35));
        Check(speaker.Messages.SequenceEqual(["Volume 0.5"]));

        var numbers = new NumberFormatInfo { NumberDecimalSeparator = "," };
        app.Localization.SetCulture("fr-FR", [], numbers);
        numbers.NumberDecimalSeparator = ".";
        app.Tick(TimeSpan.FromMilliseconds(35));
        Check(speaker.Messages.SequenceEqual(["Volume 0.5", "Volume 0,5"]));

        app.Localization.SetCulture("en-US");
        app.Tick(TimeSpan.FromMilliseconds(35));
        Check(speaker.Messages.SequenceEqual(["Volume 0.5", "Volume 0,5", "Volume 0.5"]));
    }

    private static void Check(bool value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string expression = "")
    {
        if (!value) throw new InvalidOperationException(expression);
    }
}
