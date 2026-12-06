from array import array
from pathlib import Path

from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib.tables._g_l_y_f import Glyph, GlyphCoordinates


def outline():
    pen = TTGlyphPen(None)
    pen.moveTo((0, 0))
    pen.lineTo((400, 0))
    pen.qCurveTo((480, 160), (400, 320))
    pen.lineTo((40, 320))
    pen.closePath()
    return pen.glyph()


def component(glyphs, child, transform, offset_flags):
    pen = TTGlyphPen(glyphs)
    pen.addComponent(child, transform)
    result = pen.glyph()
    result.components[0].flags |= offset_flags
    return result


glyphs = {".notdef": TTGlyphPen(None).glyph(), "shape": outline()}
unscaled, scaled = 0x1000, 0x0800
for letter, child, matrix, flags in [
    ("A", "shape", (.5, 0, 0, .5, 400, 80), unscaled),
    ("B", "shape", (-.5, 0, 0, .5, -600, 200), scaled),
    ("C", "shape", (.75, 0, 0, .5, 180, 100), 0),
    ("D", "shape", (.5, .25, -.25, .5, 600, 100), scaled),
    ("E", "D", (1, 0, 0, 1, 180, 70), 0),
    ("F", "shape", (1, 0, .5, 1, 80, 80), unscaled),
]:
    glyphs[letter] = component(glyphs, child, matrix, flags)

font = FontBuilder(1000, isTTF=True)
font.setupGlyphOrder(list(glyphs))
font.setupGlyf(glyphs)
table = font.font["glyf"]
for letter in "ABCDEF":
    # FontTools expands the transformed outline independently. Keep the same
    # quadratic contour flags so the two forms should rasterize identically.
    points, end_points, flags = table[letter].getCoordinates(table)
    flattened = Glyph()
    flattened.numberOfContours = len(end_points)
    flattened.coordinates = GlyphCoordinates(points)
    flattened.coordinates.toInt()
    flattened.endPtsOfContours = list(end_points)
    flattened.flags = array("B", flags)
    flattened.program = table["shape"].program
    glyphs[letter.lower()] = flattened

font.setupGlyphOrder(list(glyphs))
font.setupGlyf(glyphs)
font.setupCharacterMap({ord(letter): letter for letter in "ABCDEFabcdef"})
font.setupHorizontalMetrics({name: (750, getattr(glyph, "xMin", 0)) for name, glyph in glyphs.items()})
font.setupHorizontalHeader(ascent=800, descent=-200)
font.setupNameTable({"familyName": "Composite Transform Fixture", "styleName": "Regular"})
font.setupOS2(sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200)
font.setupPost()
font.font.recalcTimestamp = False
font.font["head"].created = font.font["head"].modified = 2082844800
font.save(Path(__file__).parent / "text" / "CompositeTransformFixture.ttf")
