"""Build directional legacy kern fixtures and check their positioning in HarfBuzz.

python -m pip install fonttools==4.69.1 uharfbuzz==0.57.0
python tests/WindEngine.Tests/Fixtures/create-vertical-legacy-kern.py
"""
from io import BytesIO
from pathlib import Path
from struct import pack
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

import uharfbuzz as hb
from fontTools.feaLib.builder import addOpenTypeFeaturesFromString
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib.tables.DefaultTable import DefaultTable


def pair_values(*pairs):
    count = len(pairs)
    search = 1 << (count.bit_length() - 1)
    return pack(">4H", count, search * 6, search.bit_length() - 1, (count - search) * 6) + b"".join(
        pack(">HHh", left, right, value) for left, right, value in sorted(pairs)
    )


def class_values(header, first_adjustment, second_adjustment):
    # Nonzero row classes for glyphs 1 and 2, and nonzero columns for 2 and 3.
    left = header + 8
    right = left + 8
    array = right + 8
    return (pack(">4H", 6, left, right, array)
            + pack(">4H", 1, 2, array + 6, array + 12)
            + pack(">4H", 2, 2, 2, 4)
            + pack(">9h", 0, 0, 0, 0, first_adjustment, 0, 0, 0, second_adjustment))


def compact_values():
    return (pack(">H4B", 5, 3, 3, 3, 0) + pack(">3h", 0, -250, 180)
            + bytes([0, 1, 2, 0, 0]) + bytes([0, 0, 1, 2, 0])
            + bytes([0, 0, 0, 0, 1, 0, 0, 0, 2]))


def windows(*subtables):
    return pack(">2H", 0, len(subtables)) + b"".join(
        pack(">3H", 0, 6 + len(data), coverage) + data for coverage, data in subtables
    )


def apple(*subtables):
    return pack(">2I", 0x10000, len(subtables)) + b"".join(
        pack(">I2H", 8 + len(data), coverage, 0) + data for coverage, data in subtables
    )


def make_font(kern_data=None, default_kerning=""):
    # Character, horizontal advance, vertical advance, vertical origin.
    metrics = {
        ".notdef": (None, 600, 700, 350),
        "first": (0x4E00, 600, 1400, 350),
        "second": (0x4E8C, 700, 800, 410),
        "third": (0x4E09, 500, 600, 380),
        "mark": (0x3005, 200, 0, 190),
    }
    font = FontBuilder(1000, isTTF=True)
    font.setupGlyphOrder(list(metrics))
    cmap = {scalar: name for name, (scalar, *_) in metrics.items() if scalar is not None}
    cmap.update({ord("A"): "first", ord("B"): "second", ord("C"): "third"})
    font.setupCharacterMap(cmap)
    outlines = {}
    for i, name in enumerate(metrics):
        pen = TTGlyphPen(None)
        pen.moveTo((0, 0))
        pen.lineTo((120 + 20 * i, 0))
        pen.lineTo((80, 100 + 15 * i))
        pen.lineTo((0, 80))
        pen.closePath()
        outlines[name] = pen.glyph()
    font.setupGlyf(outlines)
    font.setupHorizontalMetrics({name: (width, 0) for name, (_, width, _, _) in metrics.items()})
    font.setupHorizontalHeader(ascent=800, descent=-200)
    font.setupVerticalMetrics({
        name: (height, origin - (100 + 15 * i))
        for i, (name, (_, _, height, origin)) in enumerate(metrics.items())
    })
    font.setupVerticalHeader(ascent=800, descent=-200)
    font.setupNameTable({"familyName": "Upright Legacy Kerning", "styleName": "Regular"})
    font.setupOS2(sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200)
    font.setupPost()
    font.setupHead(created=2082844800, modified=2082844800)
    font.font.recalcTimestamp = False
    addOpenTypeFeaturesFromString(font.font, """
        languagesystem DFLT dflt;
        languagesystem hani dflt;
        languagesystem latn dflt;
        table GDEF { GlyphClassDef [first second third], , [mark], ; } GDEF;
        markClass mark <anchor 20 30> @Mark;
        feature mark { pos base first <anchor 140 280> mark @Mark; } mark;
    """ + ("feature vkrn { lookupflag IgnoreMarks; " + default_kerning + " } vkrn;" if default_kerning else ""))
    if kern_data is not None:
        kern = DefaultTable("kern")
        kern.data = kern_data
        font.font["kern"] = kern
    stream = BytesIO()
    font.save(stream)
    return stream.getvalue()


def shape(font_bytes, text, enabled=True):
    font = hb.Font(hb.Face(font_bytes))
    buf = hb.Buffer()
    buf.add_str(text)
    buf.direction = "ttb"
    buf.script = "hani"
    hb.shape(font, buf, {"vkrn": int(enabled)})
    pen = 0
    placements = []
    for info, pos in zip(buf.glyph_infos, buf.glyph_positions):
        placements.append((info.codepoint, pos.x_offset, pen - pos.y_offset))
        pen -= pos.y_advance
    return pen, placements


windows_kern = windows(
    (1, pair_values((1, 2, -60))),
    (0, pair_values((1, 2, -1200))),
    (8, pair_values((1, 2, -1100))),
    (0x0200, class_values(6, -100, 200)),
    (4, pair_values((1, 2, 500))),
    (2, pair_values((1, 2, 777))),
    (8, pack(">H", 1)),  # A truncated override cannot replace the valid adjustment.
)
windows_font = make_font(windows_kern)
apple_font = make_font(apple(
    (0, pair_values((1, 2, 50))),
    (0x8000, pair_values((1, 2, -950))),
    (0x8002, class_values(8, 0, 20)),
    (0x8003, compact_values()),
    (0xA000, pair_values((1, 2, 777))),
    (0xC000, pair_values((1, 2, 500))),
    (0x8001, b""),  # Unsupported contextual state table.
    (0x8002, pack(">H", 6)),  # A truncated class table cannot contribute.
))

# Verify painted origins and advances with equivalent GPOS vkrn pair values.
# HarfBuzz 15.0.0 selects the legacy vertical subtables but leaves advances
# unchanged in this fixture. The raw legacy values follow each table's spec.
reference = make_font(default_kerning="pos first <0 0 0 -1200> second; pos second <0 0 0 200> third;")
gpos_font = make_font(windows_kern, "pos first <0 0 0 -600> second;")
for face, text, enabled, expected in [
    (reference, "一二", True, (1000, [(1, -300, 350), (2, -350, 610)])),
    (reference, "一二三", True, (1800, [(1, -300, 350), (2, -350, 610), (3, -250, 1580)])),
    (reference, "一々二", True, (1000, [(1, -300, 350), (4, -180, 100), (2, -350, 610)])),
    (gpos_font, "一二", True, (1600, [(1, -300, 350), (2, -350, 1210)])),
    (reference, "一二", False, (2200, [(1, -300, 350), (2, -350, 1810)])),
]:
    actual = shape(face, text, enabled)
    assert actual == expected, (text, enabled, actual, expected)


with ZipFile(Path(__file__).parent / "text" / "VerticalLegacyKerning.zip", "w") as archive:
    for name, face in [("windows.ttf", windows_font), ("apple.ttf", apple_font), ("gpos.ttf", gpos_font)]:
        archive.writestr(ZipInfo(name), face, compress_type=ZIP_DEFLATED)
