using WindEngine.Graphics.Drawing;
using WindEngine.Fonts.Rasterization;
using WindEngine.Text;
using WindEngine.Text.Vertical;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Layout;
using WindEngine.Text.Shaping;

namespace WindEngine.Fonts.Drawing
{
    internal sealed class FontPainter(TrueTypeFont font, FontCache cache, int layoutLayer, bool legacy, int legacyStroke)
    {
        private readonly GlyphPainter glyphs = new(cache);

        internal void PrecacheRun(GlyphRun run)
        {
            for (int i = 0; i < run.Layers.Length; i++)
            {
                FontLayer layer = run.Layers[i];
                if (!run.EnabledLayers[i] || layer.Style.Alpha == 0) continue;
                var layout = run.Shapes[i];
                int radius = GetRadius(layer);
                float inset = layer.Style.Inset;
                Color tint = GetLayerColor(layer.Style, Color.White);
                foreach (var position in layout.Glyphs.AsSpan(0, layout.Count))
                {
                    var metrics = position.Entry.Metrics;
                    if (metrics.Width == 0 || metrics.Height == 0) continue;
                    if (inset > 0)
                    {
                        var rim = glyphs.RasterMetrics(position.Entry, metrics, radius, inset, scale: run.Scale);
                        cache.Atlas.GetGlyph(rim.Entry, rim.Radius, layer.Style.Smoothing, false, rim.Inset, false);
                    }
                    var raster = glyphs.RasterMetrics(position.Entry, metrics, radius, 0, scale: run.Scale);
                    cache.Atlas.GetGlyph(raster.Entry, raster.Radius, layer.Style.Smoothing, legacy && radius > 0, intrinsicColor: i == layoutLayer, foreground: tint);
                }
            }
        }

        internal void DrawVertical(DrawingContext g, VerticalTextLayout prepared, float x, float y, Color color, float sx = 1, float sy = 1)
        {
            font.EnsureActive();
            if (g.ClippingRectangle.IsEmpty()) return;
            Vector2 scale = new(prepared.Scale.X * sx, prepared.Scale.Y * sy);
            g.Context.FlushDraws();
            for (int i = 0; i < prepared.FontLayers.Length; i++)
            {
                var layer = prepared.FontLayers[i];
                if (!prepared.EnabledLayers[i] || layer.Style.Alpha == 0) continue;
                var layout = prepared.Layers[i];
                float left = x + g.TransX + layer.Style.OffsetX * scale.X, top = y + g.TransY + layer.Style.OffsetY * scale.Y;
                Color tint = GetLayerColor(layer.Style, color);
                int radius = GetRadius(layer);
                if (layer.Style.Inset > 0)
                    glyphs.DrawGlyphRun(g, layout.Glyphs, left, top, new Color(255, 255, 255, tint.Alpha), g.ClippingRectangle,
                        null, radius, layer.Style.Smoothing, false, layer.Style.Inset, scale: scale);
                glyphs.DrawGlyphRun(g, layout.Glyphs, left, top, tint, g.ClippingRectangle, null, radius, layer.Style.Smoothing,
                    legacy && radius > 0, 0, i == layoutLayer, scale: scale);
            }
        }

        internal void DrawText(DrawingContext g, float x, float y, string text, Color color, FRect clip, Transform2D? matrix, bool withoutEffects,
            int onlyLayer = -1, bool? rightToLeft = null)
        {
            font.EnsureActive();
            if (string.IsNullOrEmpty(text) || clip.IsEmpty() || color.Alpha == 0) return;

            g.Context.FlushDraws();
            if (rightToLeft.HasValue)
            {
                if (font.PrepareRun(text, rightToLeft, 0) is GlyphRun run)
                    DrawLayers(g, x, y, run, color, clip, run.Scale, matrix, withoutEffects, onlyLayer);
                return;
            }

            var layout = font.LayoutText(text);
            int first = onlyLayer < 0 ? 0 : onlyLayer;
            int end = onlyLayer < 0 ? layout.PaintLayerCount : Math.Min(onlyLayer + 1, layout.PaintLayerCount);
            for (int layer = first; layer < end; layer++)
            for (int i = 0; i < layout.Lines.Count; i++)
            {
                var line = layout.Lines[i];
                for (int j = 0; j < line.Fragments.Count; j++)
                {
                    var fragment = line.Fragments[j];
                    if (fragment.Prepared is GlyphRun run)
                        DrawLayers(g, x + fragment.X, y + line.Top, run, color, clip, run.Scale, matrix, withoutEffects, layer);
                }
            }
        }

        internal void DrawPreparedText(DrawingContext g, float x, float y, GlyphRun run, Color color, Vector2 scale, int layer,
            ReadOnlySpan<TextColorChange> colors = default)
        {
            font.EnsureActive();
            FRect clip = g.ClippingRectangle;
            if (clip.IsEmpty() || (colors.IsEmpty && color.Alpha == 0)) return;
            g.Context.FlushDraws();
            DrawLayers(g, x, y, run, color, clip, scale, onlyLayer: layer, colors: colors);
        }

        private void DrawLayers(DrawingContext g, float x, float y, GlyphRun run, Color color, FRect clip, Vector2 scale,
            Transform2D? matrix = null, bool withoutEffects = false, int onlyLayer = -1, ReadOnlySpan<TextColorChange> colors = default)
        {
            TextCell[] previousCells = null;
            TextHitMap colorMap = null;
            int first = onlyLayer < 0 ? 0 : onlyLayer;
            int end = onlyLayer < 0 ? run.Layers.Length : Math.Min(onlyLayer + 1, run.Layers.Length);
            for (int i = first; i < end; i++)
            {
                FontLayer layer = run.Layers[i];
                if (!run.EnabledLayers[i] || (withoutEffects && i != layoutLayer && (layer.Style.Bold > 0f || layer.Style.Inset > 0f)))
                {
                    continue;
                }

                Color tint = GetLayerColor(layer.Style, color);
                if (layer.Style.Alpha == 0 || (colors.IsEmpty && tint.Alpha == 0))
                {
                    continue;
                }

                int radius = withoutEffects ? 0 : GetRadius(layer);
                float inset = withoutEffects ? 0f : layer.Style.Inset;
                Vector2 origin = GetLayerOrigin(run, layer, x, y, scale);
                var layout = run.Shapes[i];
                if (!colors.IsEmpty && layout.Cells != previousCells)
                {
                    colorMap = new(layout.Cells);
                    previousCells = layout.Cells;
                }
                ReadOnlySpan<GlyphPosition> positions = layout.Glyphs.AsSpan(0, layout.Count);
                bool smoothing = layer.Style.Smoothing;
                if (inset > 0f)
                {
                    glyphs.DrawGlyphRun(g, positions, origin.X, origin.Y, new Color(255, 255, 255, tint.Alpha), clip, matrix, radius, smoothing, false, inset,
                        scale: scale, colors: colors, colorMap: colorMap, style: layer.Style, rtl: run.RightToLeft == true);
                }

                glyphs.DrawGlyphRun(g, positions, origin.X, origin.Y, tint, clip, matrix, radius, smoothing, legacy && radius > 0, 0f, i == layoutLayer,
                    scale: scale, colors: colors, colorMap: colorMap, style: layer.Style, rtl: run.RightToLeft == true);
            }
        }

        private Vector2 GetLayerOrigin(GlyphRun run, FontLayer layer, float x, float y, Vector2 scale)
        {
            float originY = y + layer.Style.OffsetY * scale.Y;
            if (legacy) originY += (layer.Run.Ascent - run.Ascent) * scale.Y;
            return new(x + layer.Style.OffsetX * scale.X, originY);
        }

        internal static Color GetLayerColor(ResolvedFontLayer style, Color color)
        {
            return new Color(style.FixedRgb ? style.Red : color.Red * style.Red / 255, style.FixedRgb ? style.Green : color.Green * style.Green / 255, style.FixedRgb ? style.Blue : color.Blue * style.Blue / 255, color.Alpha * style.Alpha / 255);
        }

        private int GetRadius(FontLayer layer)
        {
            return (int)Math.Ceiling((legacy ? legacyStroke : layer.Style.Bold) * FontCache.Resolution);
        }

        internal Rect GetRenderBounds(TextLayout layoutBlock)
        {
            var lines = layoutBlock.Lines;
            float left = float.PositiveInfinity;
            float top = float.PositiveInfinity;
            float right = float.NegativeInfinity;
            float bottom = float.NegativeInfinity;

            void Include(GlyphPosition position, GlyphMetrics glyph, Vector2 origin, Vector2 scale, int radius, float inset)
            {
                var raster = glyphs.RasterMetrics(position.Entry, glyph, radius, inset, scale: scale);
                if (raster.Entry != position.Entry) glyph = raster.Entry.Metrics;
                int padding = raster.Radius + GlyphRasterizer.GetInsetPadding(raster.Inset);
                float x = origin.X + (position.X + (glyph.X - padding) / raster.Resolution) * scale.X;
                float y = origin.Y + (position.Y + (glyph.Y - padding) / raster.Resolution) * scale.Y;
                float x2 = x + (glyph.Width + padding * 2) / raster.Resolution * scale.X;
                float y2 = y + (glyph.Height + padding * 2) / raster.Resolution * scale.Y;
                left = Math.Min(left, Math.Min(x, x2));
                top = Math.Min(top, Math.Min(y, y2));
                right = Math.Max(right, Math.Max(x, x2));
                bottom = Math.Max(bottom, Math.Max(y, y2));
            }

            for (int row = 0; row < lines.Count; row++)
            {
                var line = lines[row];
                for (int index = 0; index < line.Fragments.Count; index++)
                {
                    var fragment = line.Fragments[index];
                    if (fragment.Prepared is not GlyphRun run) continue;
                    for (int i = 0; i < run.Layers.Length; i++)
                    {
                        FontLayer layer = run.Layers[i];
                        if (!run.EnabledLayers[i] || layer.Style.Alpha == 0) continue;
                        int radius = GetRadius(layer);
                        Vector2 origin = GetLayerOrigin(run, layer, fragment.X, line.Top, run.Scale);
                        var layout = run.Shapes[i];
                        foreach (var position in layout.Glyphs.AsSpan(0, layout.Count))
                        {
                            var glyph = position.Entry.Metrics;
                            if (glyph.Width == 0 || glyph.Height == 0) continue;
                            if (layer.Style.Inset > 0)
                                Include(position, glyph, origin, run.Scale, radius, layer.Style.Inset);
                            Include(position, glyph, origin, run.Scale, radius, 0);
                        }
                    }
                }
            }

            if (!float.IsFinite(left))
            {
                return new Rect();
            }

            int originX = (int)Math.Floor(left);
            int originY = (int)Math.Floor(top);
            return new Rect(originX, originY, (int)Math.Ceiling(right) - originX, (int)Math.Ceiling(bottom) - originY);
        }
    }
}
