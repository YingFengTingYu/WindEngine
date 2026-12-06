"""Regenerate ContextualVerticalFixture.ttf with fonttools 4.61.1."""
from pathlib import Path

from fontTools.feaLib.builder import addOpenTypeFeaturesFromString
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen


# Glyph name, horizontal advance, vertical advance, top bearing, outline bounds.
specs = [
    (".notdef", 500, 1000, 0, (0, 0, 100, 100)),
    ("A", 400, 1000, 0, (0, 0, 300, 650)),
    ("left", 900, 1000, 0, (0, 100, 120, 750)),
    ("right", 550, 1000, 0, (0, 150, 180, 750)),
    ("plain", 600, 1000, 0, (0, 150, 220, 650)),
    ("plain.locl", 450, 1000, 0, (0, 200, 260, 700)),
    ("left.vert", 500, 250, 100, (0, 250, 500, 400)),
    ("one", 700, 250, 50, (0, 200, 600, 400)),
    ("two", 650, 250, 55, (0, 130, 550, 420)),
]
font = FontBuilder(1000, isTTF=True)
font.setupGlyphOrder([name for name, *_ in specs])
font.setupCharacterMap({
    0x41: "A",
    0x42: "right",
    0x4C: "left",
    0x58: "plain.locl",
    0x3008: "left",
    0x3009: "right",
    0x300A: "plain",
    0x4E00: "one",
    0x4E09: "left.vert",
    0x4E8C: "two",
})
outlines = {}
for name, _, _, _, (left, bottom, right, top) in specs:
    pen = TTGlyphPen(None)
    pen.moveTo((left, bottom))
    pen.lineTo((right, bottom))
    pen.lineTo((right, top))
    pen.lineTo((left, top))
    pen.closePath()
    outlines[name] = pen.glyph()
font.setupGlyf(outlines)
font.setupHorizontalMetrics({name: (advance, bounds[0]) for name, advance, _, _, bounds in specs})
font.setupHorizontalHeader(ascent=800, descent=-200)
font.setupVerticalMetrics({name: (advance, bearing) for name, _, advance, bearing, _ in specs})
font.setupVerticalHeader(ascent=500, descent=-500)
font.setupNameTable({"familyName": "Contextual Vertical Punctuation", "styleName": "Regular"})
font.setupOS2(sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200)
font.setupPost()
font.setupHead(created=2082844800, modified=2082844800)
font.font.recalcTimestamp = False
addOpenTypeFeaturesFromString(font.font, """
    languagesystem DFLT dflt;
    languagesystem hani dflt;
    languagesystem hani JAN;
    languagesystem latn dflt;
    feature locl { sub plain by plain.locl; } locl;
    lookup VerticalAlternate {
        sub left' one [two right] by left.vert;
    } VerticalAlternate;
    feature vert {
        lookup VerticalAlternate;
        script hani;
        language JAN required;
        lookup VerticalAlternate;
    } vert;
""")
font.save(Path(__file__).parent / "text" / "ContextualVerticalFixture.ttf")
