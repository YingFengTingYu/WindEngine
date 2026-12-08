namespace WindEngine.UI
{
    public sealed class UiServices
    {
        public RenderContext Render { get; }
        public ScreenScales ScreenScales => Render.ScreenScales;
        internal UiRect? SafeAreaConstraint { get; set; }
        internal UiRoundedCorners RoundedCorners { get; set; }
        public UiRect SafeAreaBounds => SafeAreaConstraint ??
            (UiViewport.TryGetCurrentScreenBounds(this, out UiRect bounds) ? bounds : UiRect.Empty);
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

        /// <summary>Intersects logical game bounds with the window's safe area when supplied by the host.</summary>
        public UiRect ConstrainToSafeArea(UiRect bounds) => ConstrainToSafeArea(bounds, UiSafeAreaEdges.None);

        /// <summary>Constrains logical bounds to the window's safe area, leaving the selected edges at their original positions.</summary>
        public UiRect ConstrainToSafeArea(UiRect bounds, UiSafeAreaEdges ignoredEdges)
            => SafeAreaConstraint is UiRect safeArea ? ConstrainToSafeArea(bounds, safeArea, ignoredEdges) : bounds;

        /// <summary>Moves an individual logical HUD rectangle away from reported physical corners when it fits.
        /// Pass the safe layout rectangle as availableBounds. The widget's size is unchanged.</summary>
        public UiRect AvoidRoundedCorners(UiRect bounds, UiRect availableBounds, UiSafeAreaEdges ignoredEdges = UiSafeAreaEdges.None)
        {
            if (RoundedCorners == default || bounds.Width <= 0 || bounds.Height <= 0) return bounds;
            UiPoint offset = RoundedCorners.GetOffset(bounds, availableBounds, ignoredEdges);
            return bounds.Offset(offset.X, offset.Y);
        }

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
