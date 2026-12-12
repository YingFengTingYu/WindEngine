using WindEngine.Graphics.Drawing;
namespace WindEngine.Platforms.Windows
{
    public enum WindowsTitleBarTheme { System, Light, Dark }
    // Values correspond to DWM_WINDOW_CORNER_PREFERENCE and DWM_SYSTEMBACKDROP_TYPE.
    public enum WindowsWindowCorners { System = 0, Square = 1, Round = 2, RoundSmall = 3 }
    public enum WindowsWindowBackdrop { System = 0, None = 1, Mica = 2, Acrylic = 3, Tabbed = 4 }

    public sealed record WindowsWindowAppearance
    {
        public WindowsTitleBarTheme Theme { get; init; }
        public WindowsWindowCorners Corners { get; init; }
        public WindowsWindowBackdrop Backdrop { get; init; }
        public Color? CaptionColor { get; init; }
        public Color? TextColor { get; init; }
        public Color? BorderColor { get; init; }
    }
}
