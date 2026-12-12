using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Devices;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Fonts;

sealed class TestHost(int width = 32, int height = 32) : IGraphicsDriverHost
{
    public nint WindowHandle => 0;
    public int BackBufferWidth { get; set; } = width;
    public int BackBufferHeight { get; set; } = height;
    public int DisplayWidth => 32;
    public int DisplayHeight => 32;
    public bool IsFullScreen => false;
    public bool IsRenderThread => true;

    public void InvokeOnRenderThread(Action action) => action();
    public T InvokeOnRenderThread<T>(Func<T> action) => action();
    public void SetCursorFromPng(ReadOnlyMemory<byte> bytes, int w, int h, MouseCursorType type)
    {
    }

    public void SetPreferredWindowSize(int width, int height)
    {
    }

    public void SetFullScreen(bool fullScreen)
    {
    }

    public void ToggleFullScreen()
    {
    }
}

sealed class TestApp : Application
{
    internal static Func<string, Stream> OpenAssets { get; set; }
    private Font font;
    public bool Drawn, ObservedCurrent;
    internal WindEngine.Display.ScreenScaleOptions Scale { get; set; }
    protected override WindEngine.Display.ScreenScaleOptions ChooseScreenScale(int drawableWidth, int drawableHeight) => Scale;
    public TestApp(IGraphicsDriver driver, IAudioDevice audio = null) : base(new AppHostServices(driver, new EmptyInput(), new TestRegistry(), _ => { }, null, audio) { OpenResourceFile = OpenAssets })
    {
    }

    protected override void OnInitialize() => this.font = Fonts.Create(9);
    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        this.Drawn = true;
        this.ObservedCurrent = ReferenceEquals(Current, this);
        graphics.Clear(Color.Black);
        graphics.SetFont(this.font);
        graphics.SetColor(Color.White);
        graphics.DrawString("中文A", 0, 14);
    }
}

sealed class EmptyInput : IInputSource
{
    public int? MaximumTouchCount => 0;

    public InputGamePadState GetGamePadState() => default;
    public InputKeyboardState GetKeyboardState() => InputKeyboardState.Empty;
    public InputMouseState GetMouseState() => default;
    public IReadOnlyList<InputTouch> GetTouchState() => Array.Empty<InputTouch>();
    public void SetTouchDisplaySize(int width, int height)
    {
    }
}

sealed class TestRegistry : IRegistry
{
    public void SetBool(string name, bool value)
    {
    }

    public bool? GetBool(string name) => null;
    public void SetInt(string name, int value)
    {
    }

    public int? GetInt(string name) => null;
    public void SetDouble(string name, double value)
    {
    }

    public double? GetDouble(string name) => null;
}
