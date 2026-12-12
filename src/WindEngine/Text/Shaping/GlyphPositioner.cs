using WindEngine.Fonts;
using WindEngine.Fonts.ColorGlyphs;
using WindEngine.Fonts.OpenType;
using WindEngine.Fonts.Rasterization;
using WindEngine.Text.Shaping.OpenType;
using WindEngine.Text.Shaping.Scripts;

namespace WindEngine.Text.Shaping;

internal sealed class GlyphPositioner(ShapingRun context)
{
    internal static FontTable GlyphClasses(OpenTypeTables tables)
    {
        var gdef = tables["GDEF"];
        return gdef.Empty ? default : gdef.Offset(4);
    }

    internal bool ApplyGlyphPositioning(Segment segment, string script, float pixels, string line, int offset,
        bool hasTextSelector, TextFeatureSlice ranges, bool vertical, bool offsetUseMark, FontTable classes)
    {
        var face = context.Faces[segment.Face];
        var tables = face.Tables;
        offsetUseMark &= script[3] == '3' && tables["GPOS"].Empty;
        bool keepMarkAdvance = script is "dev2" or "bng2" or "gur2" or "gjr2" or "ory2" or "tml2" or "tel2" or "knd2" or "mlm2" or "khmr";
        foreach (var glyph in segment.Glyphs)
        {
            glyph.Advance = tables.Advance(glyph.Id);
            if (vertical ? face.HasVerticalBitmapStrikeMetrics : face.HasBitmapStrikeMetrics)
            {
                var presentation = PresentationFor(glyph, line, offset, hasTextSelector);
                if (presentation != GlyphPresentation.Default || tables["COLR"].Empty || !tables.ColorLayers(glyph.Id).Any())
                {
                    var metricIndex = context.Cache.Metrics.Get(face, glyph.Id, pixels, presentation, verticalBitmap: vertical);
                    var metrics = metricIndex.Metrics;
                    if (metrics.Bitmap.VerticalPlacement)
                    {
                        glyph.BitmapVerticalAdvance = metrics.Advance / FontCache.Resolution;
                        glyph.BitmapVerticalOrigin = metrics.BitmapVerticalOrigin;
                    }
                    else if (metrics.Bitmap.StrikeAdvance.HasValue)
                    {
                        glyph.Advance = metrics.Advance / metrics.Scale;
                    }
                }
            }
            if (keepMarkAdvance || classes.Class(glyph.Id) != 3 || glyph.Scalar is 0x302e or 0x302f) continue;
            if (offsetUseMark) glyph.X -= glyph.Advance;
            glyph.Advance = 0;
        }
        var positioning = new OpenTypeShaper(tables, segment.Script, context.Language, true, segment.Glyphs, context.Features,
            pixels / FontCache.Resolution, ranges, vertical);
        bool kerned = positioning.ApplyPositioning(vertical ? face.VerticalOrigin : null, rightToLeft: (segment.Level & 1) != 0);
        if (script == "hang") HangulShaper.PositionHangulTones(segment.Glyphs, face, vertical);
        return kerned;
    }

    internal static GlyphPresentation PresentationFor(ShapedGlyph glyph, string line, int offset, bool hasTextSelector) =>
        hasTextSelector && line.AsSpan(glyph.Start - offset, glyph.End - glyph.Start).Contains('\ufe0e')
        ? GlyphPresentation.Text : GlyphPresentation.Default;

    internal void AppendPositionedGlyph(List<GlyphPosition> output, FontFace face, ShapedGlyph glyph, float pixels,
        float x, float y, GlyphPresentation presentation, bool vertical, int attachmentSource = -1)
    {
        int before = output.Count;
        var tables = face.Tables;
        bool color = presentation == GlyphPresentation.Default;
        if (color && !tables["COLR"].Empty && !face.HasSvgGlyph(glyph.Id) && ColorGlyphPaint.Root(tables["COLR"], glyph.Id).Empty)
            foreach (var layer in tables.ColorLayers(glyph.Id))
                output.Add(new(context.Cache.Metrics.Get(face, layer.Glyph, pixels, GlyphPresentation.Outline), x, y, layer.Color,
                    Source: glyph.Start, SourceEnd: glyph.End, BaseGlyphId: glyph.Id, AttachmentSource: attachmentSource));
        if (before != output.Count) return;
        var metricIndex = context.Cache.Metrics.Get(face, glyph.Id, pixels, presentation, verticalBitmap: vertical);
        output.Add(new(metricIndex, x, y, Source: glyph.Start, SourceEnd: glyph.End, AttachmentSource: attachmentSource));
        if (color && face.Bitmaps?.DrawOutlines == true && metricIndex.Metrics.Bitmap.RelativeToOutline && face.HasOutline(glyph.Id))
            output.Add(new(context.Cache.Metrics.Get(face, glyph.Id, pixels, GlyphPresentation.Outline), x, y,
                Source: glyph.Start, SourceEnd: glyph.End, AttachmentSource: attachmentSource));
    }
}
