using WindEngine.Text;
using WindEngine.Fonts;
using WindEngine.Graphics.Drawing;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;

namespace WindEngine.Samples.UiGallery;

internal static class GalleryStyle
{
    internal static readonly Color Background = new(0x10151d);
    internal static readonly Color Surface = new(0x181e26);
    internal static readonly Color Inset = new(0x0c121b);
    internal static readonly Color Border = new(0x2b3847);
    internal static readonly Color Ink = new(0xf1f6fc);
    internal static readonly Color Muted = new(0xa2b2c6);
    internal static readonly Color Accent = new(0x64e5cb);
    internal static readonly Color Selection = new(0x173c3c);
    internal static readonly Color Hover = new(0x2a3b4a);

    internal static UiLabelNode Label(UiNode parent, string text, Font font, Color color, UiLayoutSpec layout, bool wrap = false) =>
        parent.Add(new UiLabelNode
        {
            Text = text, Font = font, TextColor = color, Layout = layout,
            Wrapping = wrap ? UiTextWrapping.Wrap : UiTextWrapping.NoWrap, Trimming = TextTrimming.Ellipsis
        });

    internal static UiButtonNode ActionButton(UiNode parent, string text, Font font, UiLayoutSpec layout, Action activate) =>
        parent.Add(new UiButtonNode
        {
            Text = text, Font = font, Layout = layout, Padding = new UiThickness(8, 0),
            TextColor = Ink, NormalColor = Border, HoverColor = new Color(0x385166),
            PressedColor = Selection, FocusColor = Accent, Activated = _ => activate()
        });

    internal static void StyleSlider(UiSliderNode slider)
    {
        slider.FillColor = Accent;
        slider.ThumbColor = Ink;
        slider.TrackColor = Border;
        slider.TrackThickness = 5;
        slider.ThumbSize = 18;
        slider.FocusColor = Accent;
    }
}
