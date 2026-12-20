using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Fonts;
using WindEngine.UI.Geometry;

namespace WindEngine.UI.Styling
{
    public sealed class UiStyle
    {
        public Font? Font { get; set; }
        public Color TextColor { get; set; } = Color.White;
        public Color FillColor { get; set; } = Color.Transparent;
        public Color BorderColor { get; set; } = Color.Transparent;
        public Color NormalColor { get; set; } = new(66, 92, 122, 230);
        public Color HoverColor { get; set; } = new(86, 124, 158, 240);
        public Color PressedColor { get; set; } = new(42, 64, 88, 245);
        public Color FocusColor { get; set; } = new(235, 211, 91, 255);
        public Image? Image { get; set; }
        public Image? HoverImage { get; set; }
        public Image? PressedImage { get; set; }
        public Image? DisabledImage { get; set; }
        public Rect? ImageSourceRect { get; set; }
        public UiThickness ImageSlice { get; set; } = UiThickness.Zero;
        public Color ImageTintColor { get; set; } = Color.White;
        public bool DrawImageCenter { get; set; } = true;
        public UiThickness Padding { get; set; } = UiThickness.Zero;
    }
}
