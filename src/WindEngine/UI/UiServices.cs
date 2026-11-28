namespace WindEngine.UI
{
    public sealed class UiServices
    {
        public RenderContext Render { get; }
        public ScreenScales ScreenScales => Render.ScreenScales;
        public IRegistry Registry { get; }
        public Localization Localization { get; }
        public CursorService Cursor { get; }
        public ITextInputHandler TextInput { get; set; }
        public bool[] KeyDown { get; } = new bool[512];
        public int UpdateCount { get; internal set; }
        public Font HintFont { get; set; }
        public Func<InputGamePadType, Image> GamepadButtons { get; set; } = _ => null;
        public Action TextInputCaptureRequested { get; set; }
        internal GamepadHintRenderer Hints { get; }

        public UiServices(RenderContext render, IRegistry registry, Localization localization, CursorService cursor)
        {
            Render = render ?? throw new ArgumentNullException(nameof(render));
            Registry = registry ?? throw new ArgumentNullException(nameof(registry));
            Localization = localization ?? throw new ArgumentNullException(nameof(localization));
            Cursor = cursor ?? throw new ArgumentNullException(nameof(cursor));
            Hints = new GamepadHintRenderer(this);
        }

        public void BeginTextInputCapture() => TextInputCaptureRequested?.Invoke();
    }
}
