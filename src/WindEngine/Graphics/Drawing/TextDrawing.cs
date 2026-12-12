using WindEngine.Fonts;
using WindEngine.Text;
using WindEngine.Text.Layout;

namespace WindEngine.Graphics.Drawing
{
    internal readonly struct TextDrawing(DrawingContext g)
    {
        /// <summary>The matrix origin is the left end of the text baseline.</summary>
        public void DrawStringMatrix(string text, Transform2D transform, Font font = null, Color? color = null)
        {
            Font selected = font ?? g.Font ?? throw new InvalidOperationException("No font selected.");
            g.Target.Bind();
            selected.DrawStringMatrix(g, transform, text, color ?? g.EffectiveColorMult);
        }

        public void DrawString(string @string, int x, int y)
        {
            if (g.ClippingRectangle.IsEmpty())
            {
                return;
            }

            if (g.Font != null)
            {
                g.Target.Bind();
                g.Font.DrawString(g, x, y, @string, g.EffectiveColorMult, g.ClippingRectangle);
            }
        }

        public void DrawStringF(string @string, float x, float y)
        {
            if (g.ClippingRectangle.IsEmpty())
            {
                return;
            }

            if (g.Font == null) return;
            g.Target.Bind();
            g.Font.DrawStringF(g, x, y, @string, g.EffectiveColorMult, g.ClippingRectangle);
        }

        /// <summary>Draw a prepared layout from its top-left origin using the current color.</summary>
        public void DrawText(TextLayout layout, float x, float y)
        {
            ArgumentNullException.ThrowIfNull(layout);
            DrawRetainedLayout(layout, x, y, g.EffectiveColorMult, baselineOrigin: false);
        }

        internal void DrawRetainedLayout(TextLayout layout, float x, float y, Color color, bool baselineOrigin,
            float scaleX = 1, float scaleY = 1)
        {
            if (g.ClippingRectangle.IsEmpty()) return;
            int layers = layout.PaintLayerCount;
            // A font layer spans the entire positioned layout, including separate bidi runs.
            for (int layer = 0; layer < layers; layer++)
            for (int i = 0; i < layout.Lines.Count; i++)
            {
                var line = layout.Lines[i];
                float baseline = y + (baselineOrigin ? line.Top : line.Baseline) * scaleY;
                for (int j = 0; j < line.Fragments.Count; j++)
                {
                    var fragment = line.Fragments[j];
                    float left = x + fragment.X * scaleX;
                    if (fragment.Prepared is { } run && run.Text == fragment.Text && run.RightToLeft == fragment.RightToLeft)
                        run.DrawLayer(g, left, baseline, color, layer, scaleX, scaleY);
                    else if (layer == 0 && !baselineOrigin)
                        g.Font?.DrawRun(g, left, baseline, fragment.Text, color, g.ClippingRectangle, fragment.RightToLeft);
                }
            }
        }

        public void DrawText(VerticalTextLayout layout, float x, float y)
        {
            ArgumentNullException.ThrowIfNull(layout);
            layout.Font.DrawVertical(g, layout, x, y, g.EffectiveColorMult);
        }

        public void DrawTextFragment(TextFragment fragment, float x, float y)
        {
            if (g.ClippingRectangle.IsEmpty()) return;
            if (fragment.Prepared is { } run && run.Text == fragment.Text && run.RightToLeft == fragment.RightToLeft)
                run.Draw(g, x + fragment.X, y, g.EffectiveColorMult);
            else g.Font?.DrawRun(g, x + fragment.X, y, fragment.Text, g.EffectiveColorMult, g.ClippingRectangle, fragment.RightToLeft);
        }

        internal void DrawPreparedRun(PreparedTextRun run, float x, float baseline, float scaleX, float scaleY, int layer = -1)
        {
            if (g.ClippingRectangle.IsEmpty()) return;
            if (layer < 0) run.Draw(g, x, baseline, g.EffectiveColorMult, scaleX, scaleY);
            else run.DrawLayer(g, x, baseline, g.EffectiveColorMult, layer, scaleX, scaleY);
        }
    }
}
