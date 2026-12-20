using WindEngine.Input;
using WindEngine.Display;
using WindEngine.App.Storage;
using WindEngine.Graphics.Imaging;
using WindEngine.Text.Unicode;
using WindEngine.Fonts;
using WindEngine.UI.Containers;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.TextEditing;

namespace WindEngine.UI.Core
{
    public sealed class UiServices
    {
        internal DictionaryLineBreaks DictionaryBreaks { get; set; }
        public Viewport Viewport { get; internal set; }
        internal UiRect? SafeAreaConstraint { get; set; }
        public UiRect SafeAreaBounds => SafeAreaConstraint ??
            (UiViewport.TryGetCurrentScreenBounds(this, out UiRect bounds) ? bounds : UiRect.Empty);
        public IRegistry Registry { get; }
        public Localization Localization { get; }
        public CursorService Cursor { get; }
        internal UiTextInputSession TextSession { get; }
        public ITextInputHandler? TextInput { get; set; }
        private IClipboardHandler localClipboard;
        internal IClipboardHandler TextClipboard => TextInput as IClipboardHandler ?? (localClipboard ??= new LocalTextClipboard());

        // Some hosts have no text clipboard service (for example a TV remote
        // and native keyboard dialog). Keep edits usable inside this app.
        private sealed class LocalTextClipboard : IClipboardHandler
        {
            private string text = string.Empty;
            public string GetClipboardText() => text;
            public void SetClipboardText(string value) => text = value ?? string.Empty;
        }
        public bool[] KeyDown { get; } = new bool[512];
        public int UpdateCount { get; internal set; }
        public Font? HintFont { get; set; }
        public Func<InputGamePadType, Image?> GamepadButtons { get; set; } = _ => null;
        public Action? TextInputCaptureRequested { get; set; }
        internal GamepadHintRenderer Hints { get; }
        // Apply a host's system convention to UI actions and their icons only.
        internal bool SwapConfirmAndBack { get; set; }

        internal InputGamePadState NavigationState(InputGamePadState state)
        {
            if (!SwapConfirmAndBack || state.IsKeyboard || !state.IsConnected) return state;
            const InputGamePadButtons pair = InputGamePadButtons.A | InputGamePadButtons.B;
            return (state.Buttons & pair) is InputGamePadButtons.A or InputGamePadButtons.B
                ? state with { Buttons = state.Buttons ^ pair }
                : state;
        }

        internal GamepadGlyph NavigationGlyph(GamepadGlyph glyph) => SwapConfirmAndBack ? glyph switch
        {
            GamepadGlyph.Confirm => GamepadGlyph.Back,
            GamepadGlyph.Back => GamepadGlyph.Confirm,
            _ => glyph
        } : glyph;

        public UiServices(Viewport viewport, IRegistry registry, Localization localization, CursorService cursor, FontCatalog? fonts = null)
        {
            Viewport = viewport ?? throw new ArgumentNullException(nameof(viewport));
            DictionaryBreaks = fonts?.DictionaryBreaks;
            Registry = registry ?? throw new ArgumentNullException(nameof(registry));
            Localization = localization ?? throw new ArgumentNullException(nameof(localization));
            Cursor = cursor ?? throw new ArgumentNullException(nameof(cursor));
            TextSession = new(this);
            Hints = new GamepadHintRenderer(this);
        }

        /// <summary>Intersects logical game bounds with the window's safe area when supplied by the host.</summary>
        public UiRect ConstrainToSafeArea(UiRect bounds) => ConstrainToSafeArea(bounds, UiSafeAreaEdges.None);

        /// <summary>Constrains logical bounds to the window's safe area, leaving the selected edges at their original positions.</summary>
        public UiRect ConstrainToSafeArea(UiRect bounds, UiSafeAreaEdges ignoredEdges)
            => SafeAreaConstraint is UiRect safeArea ? ConstrainToSafeArea(bounds, safeArea, ignoredEdges) : bounds;

        internal static UiRect ConstrainToSafeArea(UiRect bounds, UiRect safeArea, UiSafeAreaEdges ignoredEdges)
        {
            float left = (ignoredEdges & UiSafeAreaEdges.Left) == 0 ? Math.Max(bounds.Left, safeArea.Left) : bounds.Left;
            float top = (ignoredEdges & UiSafeAreaEdges.Top) == 0 ? Math.Max(bounds.Top, safeArea.Top) : bounds.Top;
            float right = (ignoredEdges & UiSafeAreaEdges.Right) == 0 ? Math.Min(bounds.Right, safeArea.Right) : bounds.Right;
            float bottom = (ignoredEdges & UiSafeAreaEdges.Bottom) == 0 ? Math.Min(bounds.Bottom, safeArea.Bottom) : bounds.Bottom;
            return new UiRect(left, top, Math.Max(0f, right - left), Math.Max(0f, bottom - top));
        }

        public void BeginTextInputCapture() => TextInputCaptureRequested?.Invoke();
    }
}
