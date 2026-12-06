"""Regenerate the horizontal and upright cursive GPOS fixtures and verify HarfBuzz positions.

python -m pip install fonttools==4.69.1 uharfbuzz==0.57.0
python tests/WindEngine.Tests/Fixtures/create-upright-cursive.py
"""
from pathlib import Path

import uharfbuzz as hb
from fontTools.feaLib.builder import addOpenTypeFeaturesFromString
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import TTFont


def make_font(path):
    # Glyph name, cmap value, horizontal and vertical advances, vertical origin.
    metrics = [
        (".notdef", None, 600, 900, 350),
        ("first", 0x4E00, 600, 1400, 350),
        ("second", 0x4E8C, 700, 850, 420),
        ("third", 0x4E09, 500, 900, 390),
        ("mark", 0x3005, 200, 300, 170),
    ]
    font = FontBuilder(1000, isTTF=True)
    font.setupGlyphOrder([name for name, *_ in metrics])
    cmap = {scalar: name for name, scalar, *_ in metrics if scalar is not None}
    cmap.update({ord("A"): "first", ord("B"): "second"})
    font.setupCharacterMap(cmap)
    outlines = {}
    for i, (name, *_) in enumerate(metrics):
        pen = TTGlyphPen(None)
        pen.moveTo((0, 0))
        pen.lineTo((90 + 30 * i, 0))
        pen.lineTo((110, 160 + 20 * i))
        pen.lineTo((0, 120))
        pen.closePath()
        outlines[name] = pen.glyph()
    font.setupGlyf(outlines)
    font.setupHorizontalMetrics({name: (width, 0) for name, _, width, _, _ in metrics})
    font.setupHorizontalHeader(ascent=800, descent=-200)
    font.setupVerticalMetrics({
        name: (height, origin - (160 + 20 * i)) for i, (name, _, _, height, origin) in enumerate(metrics)
    })
    font.setupVerticalHeader(ascent=800, descent=-200)
    font.setupNameTable({"familyName": "Upright Cursive", "styleName": "Regular"})
    font.setupOS2(sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200)
    font.setupPost()
    font.setupHead(created=2082844800, modified=2082844800)
    font.font.recalcTimestamp = False
    addOpenTypeFeaturesFromString(font.font, """
        languagesystem DFLT dflt;
        languagesystem hani dflt;
        languagesystem latn dflt;
        table GDEF { GlyphClassDef [first second third], , [mark], ; } GDEF;
        feature dist {
            pos first <30 40 0 0>;
            pos second <80 60 0 100>;
        } dist;
        feature curs {
            lookupflag IgnoreMarks;
            pos cursive first <anchor NULL> <anchor 220 -50>;
            pos cursive second <anchor 100 270> <anchor 160 -100>;
            pos cursive third <anchor 130 230> <anchor NULL>;
        } curs;
        lookup AttachBack useExtension {
            lookupflag RightToLeft IgnoreMarks;
            pos cursive first <anchor NULL> <anchor 220 -50>;
            pos cursive second <anchor 100 270> <anchor 160 -100>;
            pos cursive third <anchor 130 230> <anchor NULL>;
        } AttachBack;
        feature ss01 { lookup AttachBack; } ss01;
        markClass mark <anchor 20 20> @Mark;
        feature mark { pos base second <anchor 180 360> mark @Mark; } mark;
        feature vkrn { pos first <10 0 0 0>; } vkrn;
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


path = Path(__file__).parent / "text" / "UprightCursiveFixture.ttf"
make_font(path)
font = hb.Font(hb.Face(path.read_bytes()))
font.ppem = (100, 100)
for text, features, expected in [
    ("一二", {}, (1220, [(1, 0, -260, 310, 360), (2, 1, -140, 630, 860)])),
    ("一二三", {}, (1470, [(1, 0, -260, 310, 360), (2, 1, -140, 630, 370), (3, 2, -110, 960, 740)])),
    ("一二三", {"curs": 0, "ss01": 1}, (1470, [
        (1, 0, -390, 310, 360), (2, 1, -280, 630, 370), (3, 2, -250, 960, 740),
    ])),
    ("一二々三", {}, (1470, [(1, 0, -260, 310, 360), (2, 1, -140, 630, 370), (4, 2, 10, 290, 0), (3, 3, -110, 960, 740)])),
    ("一二三", {"curs": [(1, 2, 0)]}, (3250, [
        (1, 0, -260, 310, 1400), (2, 1, -270, 1760, 950), (3, 2, -250, 2740, 900),
    ])),
]:
    actual = shape(font, text, {"curs": 1, "dist": 1, "mark": 1, "vkrn": 1, **features})
    assert actual == expected, (text, features, actual, expected)


horizontal_path = path.with_name("HorizontalCursiveFixture.ttf")
horizontal = TTFont(path, recalcTimestamp=False)
for table in horizontal["cmap"].tables:
    table.cmap.update({0x0301: "mark", 0x0628: "first", 0x062A: "second", 0x062B: "third", 0x064E: "mark"})
del horizontal["GPOS"]
del horizontal["GDEF"]
addOpenTypeFeaturesFromString(horizontal, """
    languagesystem DFLT dflt;
    languagesystem hani dflt;
    languagesystem arab dflt;
    table GDEF { GlyphClassDef [first second third], , [mark], ; } GDEF;
    feature dist {
        pos first <30 40 0 0>;
        pos second <80 60 0 0>;
    } dist;
    lookup LtrChain {
        lookupflag IgnoreMarks;
        pos cursive first <anchor NULL> <anchor 220 -50>;
        pos cursive second <anchor 100 270> <anchor 160 -100>;
        pos cursive third <anchor 130 230> <anchor NULL>;
    } LtrChain;
    lookup LtrBack useExtension {
        lookupflag RightToLeft IgnoreMarks;
        pos cursive first <anchor NULL> <anchor 220 -50>;
        pos cursive second <anchor 100 270> <anchor 160 -100>;
        pos cursive third <anchor 130 230> <anchor NULL>;
    } LtrBack;
    lookup RtlChain {
        lookupflag IgnoreMarks;
        pos cursive first <anchor NULL> <anchor 480 -50>;
        pos cursive second <anchor 620 270> <anchor 120 -100>;
        pos cursive third <anchor 580 230> <anchor NULL>;
    } RtlChain;
    lookup RtlBack useExtension {
        lookupflag RightToLeft IgnoreMarks;
        pos cursive first <anchor NULL> <anchor 480 -50>;
        pos cursive second <anchor 620 270> <anchor 120 -100>;
        pos cursive third <anchor 580 230> <anchor NULL>;
    } RtlBack;
    feature curs {
        script hani; lookup LtrChain;
        script arab; lookup RtlChain;
    } curs;
    feature ss01 {
        script hani; lookup LtrBack;
        script arab; lookup RtlBack;
    } ss01;
    markClass mark <anchor 20 20> @Mark;
    feature mark { pos base second <anchor 180 360> mark @Mark; } mark;
    feature kern {
        pos first <0 10 0 0>;
        pos third <0 20 0 0>;
    } kern;
""")
horizontal.save(horizontal_path)
horizontal_font = hb.Font(hb.Face(horizontal_path.read_bytes()))
horizontal_font.ppem = (100, 100)


def horizontal_shape(text, script, direction, features):
    buf = hb.Buffer()
    buf.add_str(text)
    buf.direction = direction
    buf.script = script
    hb.shape(horizontal_font, buf, {"dist": 1, **features})
    pen = 0
    placements = []
    for info, pos in zip(buf.glyph_infos, buf.glyph_positions):
        placements.append((info.codepoint, pen + pos.x_offset, -pos.y_offset, pos.x_advance))
        pen += pos.x_advance
    return pen, placements


for text, script, direction, features, expected in [
    ("一二三", "hani", "ltr", {}, (680, [(1, 30, -50, 250), (2, 150, 270, 60), (3, 180, 580, 370)])),
    ("一二́三", "hani", "ltr", {}, (680, [(1, 30, -50, 250), (2, 150, 270, 60), (4, 310, -60, 0), (3, 180, 580, 370)])),
    ("بتث", "arab", "rtl", {}, (1170, [(3, 0, 580, 580), (2, 460, 270, 500), (1, 600, -50, 90)])),
    ("بتَث", "arab", "rtl", {"ss01": 1}, (1170, [(3, 0, -20, 580), (4, 620, -670, 0), (2, 460, -350, 500), (1, 600, -680, 90)])),
]:
    actual = horizontal_shape(text, script, direction, features)
    assert actual == expected, (text, features, actual, expected)
