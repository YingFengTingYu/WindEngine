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
from fontTools.misc.psCharStrings import T2CharString
from fontTools.otlLib.builder import buildDevice
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.pens.t2CharStringPen import T2CharStringPen
from fontTools.ttLib import TTFont, newTable
from fontTools.varLib.builder import buildVarData, buildVarDevTable, buildVarRegionList, buildVarStore
from fontTools.varLib.instancer import instantiateVariableFont


def make_font():
    inputs = {"一二三": "design", "四五": "contour", "六七": "device", "八九十": "duplicate",
              "甲乙丙": "wrongCount", "丁戊": "outside", "己庚": "damaged", "辛壬": "invalidPoint", "ab": "latin"}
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
            pen.addComponent(cmap[ord("五")], (.5, 0, 0, .5, 0, 0))
            composite = pen.glyph()
            attached = composite.components[1]
            del attached.x, attached.y
            attached.firstPt, attached.secondPt = 1, 1
            outlines[glyph] = composite
            continue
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
            LigatureCaretByIndex contour 4;
            LigatureCaretByPos device 475;
            LigatureCaretByPos duplicate 300 450;
            LigatureCaretByPos wrongCount 475;
            LigatureCaretByPos outside 825;
            LigatureCaretByPos damaged 475;
            LigatureCaretByIndex invalidPoint 4;
            LigatureCaretByPos latin 350;
        }} GDEF;
    """)
    return font


def make_cubic_font(variable):
    inputs = {"一二": "design", "三四": "adjusted"}
    cmap = {ord(char): f"uni{ord(char):04X}" for char in "".join(inputs)}
    glyphs = [".notdef", *cmap.values(), *inputs.values()]
    font = FontBuilder(1000, isTTF=False)
    font.setupGlyphOrder(glyphs)
    font.setupCharacterMap(cmap)
    font.setupNameTable({"familyName": "Cubic Carets", "styleName": "Regular"})
    outlines = {}
    for glyph in glyphs:
        pen = T2CharStringPen(None if variable else 600, None, CFF2=variable)
        pen.moveTo((100, 225))
        pen.curveTo((200, 225), (400, 300), (400, 450))
        pen.lineTo((400, 600))
        pen.lineTo((100, 600))
        pen.closePath()
        outlines[glyph] = pen.getCharString()
    if variable:
        # Blend the adjusted glyph's first curve independently of its GDEF caret.
        outlines["adjusted"] = T2CharString(program=[
            100, 225, "rmoveto", 100, 200, 20, -20, 2, "blend", 75, 150, "hvcurveto",
            150, -300, "vlineto",
        ])
        font.setupFvar([("wght", 400, 400, 800, "Weight")], [])
        font.setupCFF2(outlines, regions=[{"wght": (0.0, 1.0, 1.0)}])
    else:
        font.setupCFF("CffCarets-Regular", {}, outlines, {})
    font.setupHorizontalMetrics({glyph: (600, 100) for glyph in glyphs})
    font.setupHorizontalHeader(ascent=800, descent=-200)
    font.setupVerticalMetrics({glyph: (1100, 100) for glyph in glyphs})
    font.setupVerticalHeader(ascent=500, descent=-500)
    vorg = newTable("VORG")
    vorg.majorVersion, vorg.minorVersion = 1, 0
    vorg.defaultVertOriginY, vorg.VOriginRecords = 700, {}
    font.font["VORG"] = vorg
    font.setupOS2(sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200)
    font.setupPost()
    font.setupHead(created=2082844800, modified=2082844800)
    font.font.recalcTimestamp = False
    substitutions = " ".join(f"sub {' '.join(cmap[ord(char)] for char in word)} by {glyph};"
                             for word, glyph in inputs.items())
    addOpenTypeFeaturesFromString(font.font, f"""
        languagesystem DFLT dflt;
        languagesystem hani dflt;
        feature liga {{ {substitutions} }} liga;
        table GDEF {{
            LigatureCaretByPos design 275;
            LigatureCaretByPos adjusted 425;
        }} GDEF;
    """)
    caret, = carets(font.font, "adjusted")
    caret.Format = 3
    if variable:
        gdef = font.font["GDEF"].table
        gdef.Version, gdef.MarkGlyphSetsDef = 0x00010003, None
        regions = buildVarRegionList([{"wght": (0.0, 1.0, 1.0)}], ["wght"])
        gdef.VarStore = buildVarStore(regions, [buildVarData([0], [[100]])])
        caret.DeviceTable = buildVarDevTable(0)
    else:
        caret.DeviceTable = buildDevice({40: 2})
    return font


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


def caret_positions(path, word, glyph, size, direction="ttb", weight=None):
    hb_font = hb.Font(hb.Face(path.read_bytes()))
    hb_font.ppem = (size, size)
    if weight is not None:
        hb_font.set_variations({"wght": weight})
    buffer = hb.Buffer()
    buffer.add_str(word)
    buffer.guess_segment_properties()
    buffer.direction = direction
    hb.shape(hb_font, buffer, {"liga": True, "dist": True})
    with TTFont(path) as font:
        assert [item.codepoint for item in buffer.glyph_infos] == [font.getGlyphID(glyph)]
        if weight is not None:
            font = instantiateVariableFont(font, {"wght": weight})
        position, = buffer.glyph_positions
        vertical = direction == "ttb"
        assert (position.y_advance if vertical else position.x_advance) == (-1100 if vertical else 600)
        coords = []
        for caret in carets(font, glyph):
            if caret.Format == 2:
                points, _, _ = font["glyf"][glyph].getCoordinates(font["glyf"])
                coordinate = points[caret.CaretValuePoint][int(vertical)]
            else:
                coordinate = caret.Coordinate
            offset = (-position.y_offset - coordinate if vertical else position.x_offset + coordinate) * size / hb_font.face.upem
            if caret.Format == 3 and caret.DeviceTable.StartSize <= size <= caret.DeviceTable.EndSize:
                delta = caret.DeviceTable.DeltaValue[size - caret.DeviceTable.StartSize]
                offset += -delta if vertical else delta
            coords.append(offset)
        return sorted(coords)


directory = Path(__file__).parent / "text"
static_path = directory / "UprightCaretFixture.ttf"
variable_path = directory / "UprightCaretVariableFixture.ttf"
cff_path = directory / "CffCaretFixture.otf"
cff2_path = directory / "Cff2CaretFixture.otf"
font = make_font()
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

make_cubic_font(False).save(cff_path)
make_cubic_font(True).save(cff2_path)

assert caret_positions(static_path, "一二三", "design", 40) == [8, 30]
assert caret_positions(static_path, "四五", "contour", 40) == [15]
assert caret_positions(static_path, "四五", "contour", 40, "ltr") == [10]
assert caret_positions(static_path, "六七", "device", 40) == [11]
assert caret_positions(static_path, "六七", "device", 48) == [10.8]
assert caret_positions(variable_path, "六七", "device", 40, weight=400) == [9]
assert caret_positions(variable_path, "六七", "device", 40, weight=800) == [1]
for path in (cff_path, cff2_path):
    assert caret_positions(path, "一二", "design", 40) == [17]
    assert caret_positions(path, "一二", "design", 40, "ltr") == [11]
assert caret_positions(cff_path, "三四", "adjusted", 40) == [9]
assert caret_positions(cff_path, "三四", "adjusted", 40, "ltr") == [19]
for weight, vertical, horizontal in ((400, 11, 17), (800, 7, 21)):
    assert caret_positions(cff2_path, "三四", "adjusted", 40, weight=weight) == [vertical]
    assert caret_positions(cff2_path, "三四", "adjusted", 40, "ltr", weight=weight) == [horizontal]
damage_offset(static_path, "damaged")
print(f"TrueType, CFF and CFF2 carets verified with HarfBuzz {hb.version_string()} and fontTools")
