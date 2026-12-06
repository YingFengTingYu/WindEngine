"""Regenerate the upright GPOS fixture and its reference positions.

python -m pip install fonttools==4.69.1 uharfbuzz==0.57.0
python tests/WindEngine.Tests/Fixtures/create-upright-positioning.py
"""
from pathlib import Path

import uharfbuzz as hb
from fontTools.feaLib.builder import addOpenTypeFeaturesFromString
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen


def make_font(path):
    metrics = {
        # Cmap value, horizontal advance, vertical advance, top side bearing.
        ".notdef": (None, 600, 700, 120),
        "first": (0x4E00, 600, 700, 120),
        "second": (0x4E8C, 700, 800, 150),
        "third": (0x4E09, 500, 1300, 100),
        "fourth": (0x56DB, 600, 250, 110),
        "fifth": (0x4E94, 550, 200, 170),
        "mark": (0x3005, 200, 300, 70),
        "mark2": (0x303B, 300, 300, 50),
    }
    font = FontBuilder(1000, isTTF=True)
    font.setupGlyphOrder(list(metrics))
    font.setupCharacterMap({scalar: glyph for glyph, (scalar, *_) in metrics.items() if scalar is not None})
    outlines = {}
    for i, glyph in enumerate(metrics):
        pen = TTGlyphPen(None)
        pen.moveTo((0, 0))
        pen.lineTo((70 + 20 * i, 0))
        pen.lineTo((60, 200 + 30 * i))
        pen.lineTo((0, 180))
        pen.closePath()
        outlines[glyph] = pen.glyph()
    font.setupGlyf(outlines)
    font.setupHorizontalMetrics({glyph: (width, 0) for glyph, (_, width, _, _) in metrics.items()})
    font.setupHorizontalHeader(ascent=800, descent=-200)
    font.setupVerticalMetrics({glyph: (height, top) for glyph, (_, _, height, top) in metrics.items()})
    font.setupVerticalHeader(ascent=800, descent=-200)
    font.setupNameTable({"familyName": "Upright Positioning", "styleName": "Regular"})
    font.setupOS2(sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200)
    font.setupPost()
    font.setupHead(created=2082844800, modified=2082844800)
    font.font.recalcTimestamp = False
    addOpenTypeFeaturesFromString(font.font, """
        languagesystem DFLT dflt;
        languagesystem hani dflt;
        @First = [second];
        @Second = [third fourth];
        table GDEF { GlyphClassDef [first second third fourth fifth], , [mark mark2], ; } GDEF;
        lookup Shift { pos third <70 110 400 -1250>; } Shift;
        feature vkrn {
            pos first <30 40 60 100> second <-20 -30 40 -50>;
            pos @First @Second <0 0 0 125>;
            lookup Chain useExtension { pos third' lookup Shift fourth fifth; } Chain;
            pos fifth <25 -75 400 50
                <device NULL> <device NULL> <device NULL> <device 100 2>>;
        } vkrn;
        feature kern { pos first second 500; } kern;
        markClass mark <anchor 20 50> @Mark;
        markClass mark2 <anchor 10 15> @Mark;
        feature mark {
            pos base first <anchor 220 315> mark @Mark;
        } mark;
        feature mkmk { pos mark mark <anchor 80 180> mark @Mark; } mkmk;
    """)
    font.save(path)


def shape(font, text, features):
    buf = hb.Buffer()
    buf.add_str(text)
    buf.direction = "ttb"
    buf.script = "hani"
    hb.shape(font, buf, features)
    pen = 0
    placements = []
    for info, pos in zip(buf.glyph_infos, buf.glyph_positions):
        placements.append((info.codepoint, info.cluster, pos.x_offset, pen - pos.y_offset, -pos.y_advance))
        pen -= pos.y_advance
    return pen, placements


path = Path(__file__).parent / "text" / "UprightPositioningFixture.ttf"
make_font(path)
font = hb.Font(hb.Face(path.read_bytes()))
font.ppem = (100, 100)
for text, features, expected in [
    ("一二", {"vkrn": 1}, (1550, [(1, 0, -270, 310, 800), (2, 1, -370, 1240, 750)])),
    ("一二", {"vkrn": [(1, 2, 0)]}, (1500, [(1, 0, -300, 350, 700), (2, 1, -350, 1110, 800)])),
    ("二三", {"vkrn": 1}, (2225, [(2, 0, -350, 410, 925), (3, 1, -250, 1315, 1300)])),
    ("三四五", {"vkrn": 1}, (570, [(3, 0, -180, 280, 50), (4, 1, -300, 480, 250), (5, 2, -250, 895, 270)])),
    ("三四", {"vkrn": 1}, (1550, [(3, 0, -250, 390, 1300), (4, 1, -300, 1730, 250)])),
    ("一々〻二", {"vkrn": 1}, (1500, [
        (1, 0, -300, 350, 700), (6, 1, -100, 85, 0), (7, 2, -30, -80, 0), (2, 3, -350, 1110, 800),
    ])),
]:
    actual = shape(font, text, features)
    assert actual == expected, (text, features, actual, expected)
