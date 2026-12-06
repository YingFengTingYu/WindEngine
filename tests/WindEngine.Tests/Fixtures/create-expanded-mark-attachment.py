"""Regenerate the expanded mark attachment fixture and verify HarfBuzz positions.

python -m pip install fonttools==4.69.1 uharfbuzz==0.57.0
python tests/WindEngine.Tests/Fixtures/create-expanded-mark-attachment.py
"""
from pathlib import Path

import uharfbuzz as hb
from fontTools.feaLib.builder import addOpenTypeFeaturesFromString
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen

sources = {"A": 400, "B": 400, "C": 400, "D": 400, "E": 400, "Z": 400}
outlines = {"first": 450, "tail": 180, "covered": 150, "joined": 740, "inlineMark": 0, "accent": 0}
metrics = {".notdef": 400, **sources, **outlines}
font = FontBuilder(1000, isTTF=True)
font.setupGlyphOrder(list(metrics))
cmap = {ord(glyph): glyph for glyph in sources}
cmap[0x0338] = "accent"
# The private-use aliases let the test paint the already-shaped glyphs independently.
cmap.update({0xE000 + index: glyph for index, glyph in enumerate(outlines)})
font.setupCharacterMap(cmap)
glyphs = {}
for index, name in enumerate(metrics):
    pen = TTGlyphPen(None)
    pen.moveTo((0, 0))
    pen.lineTo((70 + index * 6, 0))
    pen.lineTo((80, 100 + index * 8))
    pen.lineTo((0, 80))
    pen.closePath()
    glyphs[name] = pen.glyph()
font.setupGlyf(glyphs)
font.setupHorizontalMetrics({name: (advance, 0) for name, advance in metrics.items()})
font.setupHorizontalHeader(ascent=800, descent=-200)
font.setupNameTable({"familyName": "Expanded Mark Attachment Fixture", "styleName": "Regular"})
font.setupOS2(sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200)
font.setupPost()
font.font.recalcTimestamp = False
font.font["head"].created = font.font["head"].modified = 2082844800
addOpenTypeFeaturesFromString(font.font, """
    languagesystem DFLT dflt;
    languagesystem latn dflt;
    table GDEF { GlyphClassDef [A B C D E Z first tail covered], [joined], [inlineMark accent], ; } GDEF;
    feature ccmp {
        sub A by first tail;
        sub B by first covered;
        sub C by Z first tail;
        sub D by first inlineMark tail;
        sub E by first tail tail;
    } ccmp;
    feature liga { sub Z first by joined; } liga;
    markClass accent <anchor 20 0> @Attach;
    feature mark {
        pos base first <anchor 280 600 contourpoint 2> mark @Attach;
        pos base covered <anchor 120 650> mark @Attach;
        pos ligature joined <anchor 200 500> mark @Attach
            ligComponent <anchor 580 650> mark @Attach;
    } mark;
""")
path = Path(__file__).parent / "text" / "ExpandedMarkAttachmentFixture.ttf"
font.save(path)

reference = hb.Font(hb.Face(path.read_bytes()))
reference.ppem = (100, 100)
for text, expected in [
    ("A\u0338", (630, [("first", 0, 0), ("tail", 450, 0), ("accent", 260, 600)])),
    ("B\u0338", (600, [("first", 0, 0), ("covered", 450, 0), ("accent", 550, 650)])),
    ("C\u0338", (920, [("joined", 0, 0), ("tail", 740, 0), ("accent", 560, 650)])),
    ("D\u0338", (630, [("first", 0, 0), ("inlineMark", 450, 0), ("tail", 450, 0), ("accent", 630, 0)])),
    ("E\u0338", (810, [("first", 0, 0), ("tail", 450, 0), ("tail", 630, 0), ("accent", 260, 600)])),
]:
    buffer = hb.Buffer()
    buffer.add_str(text)
    buffer.guess_segment_properties()
    hb.shape(reference, buffer)
    pen = 0
    result = []
    for info, pos in zip(buffer.glyph_infos, buffer.glyph_positions):
        result.append((list(metrics)[info.codepoint], pen + pos.x_offset, pos.y_offset))
        pen += pos.x_advance
    assert (pen, result) == expected, (hb.version_string(), text, (pen, result), expected)
