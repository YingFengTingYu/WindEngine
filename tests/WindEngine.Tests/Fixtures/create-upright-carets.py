"""Regenerate the imported fixture fonts and verify their caret geometry.

python -m pip install fonttools==4.61.1 uharfbuzz==0.53.3
python tests/WindEngine.Tests/Fixtures/create-upright-carets.py
"""
from copy import deepcopy
from pathlib import Path
from struct import pack_into, unpack_from

import uharfbuzz as hb
from fontTools.feaLib.builder import addOpenTypeFeaturesFromString
from fontTools.fontBuilder import FontBuilder
from fontTools.otlLib.builder import buildDevice
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import TTFont
from fontTools.varLib.builder import buildVarData, buildVarDevTable, buildVarRegionList, buildVarStore
from fontTools.varLib.instancer import instantiateVariableFont


def make_font():
    inputs = {"一二三": "design", "四五": "contour", "六七": "device", "八九十": "duplicate",
              "甲乙丙": "wrongCount", "丁戊": "outside", "己庚": "damaged", "ab": "latin"}
    cmap = {ord(char): f"uni{ord(char):04X}" for char in "".join(inputs) + "A"}
    glyphs = [".notdef", *cmap.values(), *inputs.values()]
    font = FontBuilder(1000, isTTF=True)
    font.setupGlyphOrder(glyphs)
    font.setupCharacterMap(cmap)
    outlines = {}
    for glyph in glyphs:
        if glyph == "contour":
            pen = TTGlyphPen(outlines)
            pen.addComponent(cmap[ord("四")], (1, 0, 0, 1, 0, 100))
        else:
            pen = TTGlyphPen(None)
            pen.moveTo((100, 225))
            pen.lineTo((400, 225))
            pen.lineTo((400, 600))
            pen.lineTo((100, 600))
            pen.closePath()
        outlines[glyph] = pen.glyph()
    font.setupGlyf(outlines)
    font.setupHorizontalMetrics({glyph: (600, 100) for glyph in glyphs})
    font.setupHorizontalHeader(ascent=800, descent=-200)
    font.setupVerticalMetrics({glyph: (1100 if glyph in inputs.values() else 1000, 0 if glyph == "contour" else 100)
                               for glyph in glyphs})
    font.setupVerticalHeader(ascent=500, descent=-500)
    font.setupNameTable({"familyName": "Upright Carets", "styleName": "Regular"})
    font.setupOS2(sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200)
    font.setupPost()
    font.setupHead(created=2082844800, modified=2082844800)
    font.font.recalcTimestamp = False
    substitutions = " ".join(f"sub {' '.join(cmap[ord(char)] for char in word)} by {glyph};"
                             for word, glyph in inputs.items())
    addOpenTypeFeaturesFromString(font.font, f"""
        languagesystem DFLT dflt;
        languagesystem hani dflt;
        languagesystem latn dflt;
        feature liga {{ {substitutions} }} liga;
        feature dist {{ pos design <0 50 0 0>; }} dist;
        table GDEF {{
            LigatureCaretByPos design -100 450;
            LigatureCaretByIndex contour 0;
            LigatureCaretByPos device 475;
            LigatureCaretByPos duplicate 300 450;
            LigatureCaretByPos wrongCount 475;
            LigatureCaretByPos outside 825;
            LigatureCaretByPos damaged 475;
            LigatureCaretByPos latin 350;
        }} GDEF;
    """)
    return font, inputs


def carets(font, glyph):
    records = font["GDEF"].table.LigCaretList
    return records.LigGlyph[records.Coverage.glyphs.index(glyph)].CaretValue


def damage_offset(path, glyph):
    with TTFont(path) as font:
        entry = font.reader.tables["GDEF"]
        index = font["GDEF"].table.LigCaretList.Coverage.glyphs.index(glyph)
    data = bytearray(path.read_bytes())
    list_start = entry.offset + unpack_from(">H", data, entry.offset + 8)[0]
    ligature_start = list_start + unpack_from(">H", data, list_start + 4 + 2 * index)[0]
    pack_into(">H", data, ligature_start + 2, 0xFFFE)
    path.write_bytes(data)


def vertical_positions(path, word, glyph, size, weight=None):
    hb_font = hb.Font(hb.Face(path.read_bytes()))
    hb_font.ppem = (size, size)
    if weight is not None:
        hb_font.set_variations({"wght": weight})
    buffer = hb.Buffer()
    buffer.add_str(word)
    buffer.guess_segment_properties()
    buffer.direction = "ttb"
    hb.shape(hb_font, buffer, {"liga": True, "dist": True})
    with TTFont(path) as font:
        assert [item.codepoint for item in buffer.glyph_infos] == [font.getGlyphID(glyph)]
        if weight is not None:
            font = instantiateVariableFont(font, {"wght": weight})
        position, = buffer.glyph_positions
        assert position.y_advance == -1100
        coords = []
        for caret in carets(font, glyph):
            if caret.Format == 2:
                points, _, _ = font["glyf"][glyph].getCoordinates(font["glyf"])
                coordinate = points[caret.CaretValuePoint][1]
            else:
                coordinate = caret.Coordinate
            offset = (-position.y_offset - coordinate) * size / hb_font.face.upem
            if caret.Format == 3 and caret.DeviceTable.StartSize <= size <= caret.DeviceTable.EndSize:
                offset -= caret.DeviceTable.DeltaValue[size - caret.DeviceTable.StartSize]
            coords.append(offset)
        return sorted(coords)


directory = Path(__file__).parent / "text"
static_path = directory / "UprightCaretFixture.ttf"
variable_path = directory / "UprightCaretVariableFixture.ttf"
font, inputs = make_font()
variable = deepcopy(font)
device, = carets(font.font, "device")
device.Format, device.DeviceTable = 3, buildDevice({40: -2})
first, second = carets(font.font, "duplicate")
second.Coordinate = first.Coordinate
font.save(static_path)

variable.setupFvar([("wght", 400, 400, 800, "Weight")], [])
variable.setupGvar({})
gdef = variable.font["GDEF"].table
gdef.Version, gdef.MarkGlyphSetsDef = 0x00010003, None
regions = buildVarRegionList([{"wght": (0.0, 1.0, 1.0)}], ["wght"])
gdef.VarStore = buildVarStore(regions, [buildVarData([0], [[200]])])
caret, = carets(variable.font, "device")
caret.Format, caret.DeviceTable = 3, buildVarDevTable(0)
variable.save(variable_path)

assert vertical_positions(static_path, "一二三", "design", 40) == [8, 30]
assert vertical_positions(static_path, "四五", "contour", 40) == [15]
assert vertical_positions(static_path, "六七", "device", 40) == [11]
assert vertical_positions(static_path, "六七", "device", 48) == [10.8]
assert vertical_positions(variable_path, "六七", "device", 40, 400) == [9]
assert vertical_positions(variable_path, "六七", "device", 40, 800) == [1]
damage_offset(static_path, "damaged")
print(f"{static_path.name} and {variable_path.name}: verified with HarfBuzz {hb.version_string()} and fontTools")
