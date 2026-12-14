using WindEngine.Fonts;
using WindEngine.Text;
using WindEngine.Text.Vertical;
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
            BclCompat.ThrowIfNull(layout);
            DrawRetainedLayout(layout, x, y, g.EffectiveColorMult, baselineOrigin: false);
        }

        internal void DrawRetainedLayout(TextLayout layout, float x, float y, Color color, bool baselineOrigin,
            float scaleX = 1, float scaleY = 1, TextColorChange[] colors = null)
        {
            if (g.ClippingRectangle.IsEmpty()) return;
            List<TextColorChange> changes = null;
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
                    {
                        if (colors == null) DrawRun(run, left, baseline, color, layer, scaleX, scaleY);
                        else DrawTagged(run, fragment.SourceOffset, left, baseline, colors, layer, ref changes);
                    }
                    else if (layer == 0 && !baselineOrigin)
                        g.Font?.DrawRun(g, left, baseline, fragment.Text, color, g.ClippingRectangle, fragment.RightToLeft);
                }
            }
        }

        public void DrawText(VerticalTextLayout layout, float x, float y)
        {
            BclCompat.ThrowIfNull(layout);
            layout.Font.DrawVertical(g, layout, x, y, g.EffectiveColorMult);
        }

        public void DrawTextFragment(TextFragment fragment, float x, float y)
        {
            if (g.ClippingRectangle.IsEmpty()) return;
            if (fragment.Prepared is { } run && run.Text == fragment.Text && run.RightToLeft == fragment.RightToLeft)
                DrawRun(run, x + fragment.X, y, g.EffectiveColorMult);
            else g.Font?.DrawRun(g, x + fragment.X, y, fragment.Text, g.EffectiveColorMult, g.ClippingRectangle, fragment.RightToLeft);
        }

        internal void DrawPreparedRun(PreparedTextRun run, float x, float baseline, float scaleX, float scaleY, int layer = -1)
        {
            if (g.ClippingRectangle.IsEmpty()) return;
            DrawRun(run, x, baseline, g.EffectiveColorMult, layer, scaleX, scaleY);
        }

        private void DrawTagged(PreparedTextRun run, int from, float x, float baseline, TextColorChange[] colors, int layer,
            ref List<TextColorChange> changes)
        {
            if (run.Text.Length == 0) return;
            int index = TextColorChange.Find(colors, from);
            g.SetColor(colors[index].Color);
            Color first = g.EffectiveColorMult, previous = first;
            changes?.Clear();
            for (int i = index + 1; i < colors.Length && colors[i].Start < from + run.Text.Length; i++)
            {
                g.SetColor(colors[i].Color);
                Color tint = g.EffectiveColorMult;
                if (tint == previous) continue;
                changes ??= [];
                if (changes.Count == 0) changes.Add(new(0, first));
                changes.Add(new(colors[i].Start - from, tint));
                previous = tint;
            }
            if (changes is not { Count: > 0 }) DrawRun(run, x, baseline, first, layer);
#if NETSTANDARD2_1
            else DrawColored(run, x, baseline, changes.ToArray(), layer);
#else
            else DrawColored(run, x, baseline, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(changes), layer);
#endif
        }

        internal void DrawColored(PreparedTextRun run, float x, float baseline, ReadOnlySpan<TextColorChange> colors, int layer = -1)
        {
            if (run is GlyphRun glyphs)
            {
                DrawGlyphs(glyphs, x, baseline, BclCompat.ReadAt(colors,0).Color, layer, glyphs.Scale, colors);
                return;
            }
            if (layer > 0) return;
            var clip = g.ClippingRectangle;
            bool rtl = run.HitMap.Cells.Count > 0 && run.HitMap.Cells[0].RightToLeft;
            try
            {
                for (int i = 0; i < colors.Length; i++)
                {
                    int end = i + 1 < colors.Length ? BclCompat.ReadAt(colors,i + 1).Start : run.Text.Length;
                    g.ClippingRectangle = TextColorChange.Clip(clip, x + g.TransX, 1, rtl,
                        run.HitMap, 0, run.Text.Length, BclCompat.ReadAt(colors,i).Start, end);
                    if (!g.ClippingRectangle.IsEmpty()) DrawRun(run, x, baseline, BclCompat.ReadAt(colors,i).Color);
                }
            }
            finally { g.ClippingRectangle = clip; }
        }

        private void DrawGlyphs(GlyphRun run, float x, float baseline, Color color, int layer, Vector2 scale,
            ReadOnlySpan<TextColorChange> colors = default) =>
            ((TrueTypeFont)run.Font).Painter.DrawPreparedText(g, x + g.TransX, baseline + g.TransY, run, color, scale, layer, colors);

        private void DrawRun(PreparedTextRun run, float x, float baseline, Color color, int layer = -1, float scaleX = 1, float scaleY = 1)
        {
            if (run is GlyphRun glyphs)
            {
                DrawGlyphs(glyphs, x, baseline, color, layer, new(glyphs.Scale.X * scaleX, glyphs.Scale.Y * scaleY));
                return;
            }
            if (layer > 0) return;
            if (run.Block is { } block)
            {
                DrawRetainedLayout(block, x, baseline, color, baselineOrigin: true, scaleX, scaleY);
                return;
            }
            if (run.Snapshot is not { } snapshot) return; // A tab advances the pen without ink.
            Font previous = g.Font;
            g.SetFont(snapshot);
            try
            {
                if (scaleX == 1 && scaleY == 1)
                    snapshot.DrawRun(g, x, baseline, run.Text, color, g.ClippingRectangle, run.RightToLeft);
                else
                    snapshot.DrawRunMatrix(g,
                        new(scaleX, 0, x + g.TransX, 0, scaleY, baseline + g.TransY, 0, 0, 1), run.Text, color, run.RightToLeft);
            }
            finally { g.SetFont(previous); }
        }
    }
}
