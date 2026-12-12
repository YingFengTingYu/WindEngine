using WindEngine.Graphics.Drawing;
using WindEngine.Fonts;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;

namespace WindEngine.UI.Overlays
{
    internal static class UiDebugOverlay
    {
        private static readonly Color viewportColor = new(255, 255, 255, 160);
        private static readonly Color nodeColor = new(88, 190, 255, 120);
        private static readonly Color hoverColor = new(92, 255, 120, 220);
        private static readonly Color focusColor = new(255, 226, 82, 240);
        private static readonly Color disabledColor = new(255, 92, 92, 150);
        private static readonly Color textColor = new(240, 248, 255, 230);
        private static readonly Color shadowColor = new(0, 0, 0, 210);
        public static void Draw(DrawingContext g, UiNode rootNode, UiViewport viewport, UiInputRouter inputRouter, Font font)
        {
            DrawBounds(g, viewport.ScreenBounds, viewportColor);
            foreach (UiNode node in rootNode.EnumerateDepthFirst())
            {
                if (!node.Visible)
                {
                    continue;
                }

                UiRect bounds = node.GetAbsoluteBounds();
                DrawBounds(g, bounds, GetNodeColor(node, inputRouter));
                DrawLabel(g, font, node, bounds);
            }

            DrawViewportLabel(g, font, viewport, inputRouter);
        }

        private static Color GetNodeColor(UiNode node, UiInputRouter inputRouter)
        {
            if (node == inputRouter.FocusedNode)
            {
                return focusColor;
            }

            if (node == inputRouter.HoveredNode)
            {
                return hoverColor;
            }

            return node.Enabled ? nodeColor : disabledColor;
        }

        private static void DrawBounds(DrawingContext g, UiRect bounds, Color color)
        {
            Rect rect = bounds.ToRect();
            if (rect.IsEmpty())
            {
                return;
            }

            g.SetColor(color);
            g.DrawRectInside(rect);
        }

        private static void DrawLabel(DrawingContext g, Font font, UiNode node, UiRect bounds)
        {
            if (font == null || string.IsNullOrEmpty(node.DebugName))
            {
                return;
            }

            DrawString(g, font, node.DebugName, (int)bounds.X + 3, (int)bounds.Y + font.GetAscent() + 3);
        }

        private static void DrawViewportLabel(DrawingContext g, Font font, UiViewport viewport, UiInputRouter inputRouter)
        {
            if (font == null)
            {
                return;
            }

            string text = string.Format("viewport {0:0}x{1:0} origin {2:0},{3:0} capture {4}", viewport.Size.Width, viewport.Size.Height, viewport.WidgetOrigin.X, viewport.WidgetOrigin.Y, inputRouter.CapturedPointerCount);
            DrawString(g, font, text, 8, font.GetAscent() + 8);
        }

        private static void DrawString(DrawingContext g, Font font, string text, int x, int y)
        {
            g.SetFont(font);
            g.SetColor(shadowColor);
            g.DrawString(text, x + 1, y + 1);
            g.SetColor(textColor);
            g.DrawString(text, x, y);
        }
    }
}
