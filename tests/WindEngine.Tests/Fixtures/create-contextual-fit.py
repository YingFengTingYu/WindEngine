"""Regenerate the checked-in test font and verify its advances with HarfBuzz.

python -m pip install fonttools==4.61.1 uharfbuzz==0.53.3
python tests/WindEngine.Tests/Fixtures/create-contextual-fit.py
"""
from pathlib import Path

import uharfbuzz as hb
from fontTools.feaLib.builder import addOpenTypeFeaturesFromString
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen


def make_font(path):
    advances = {glyph: 100 for glyph in "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz"}
    advances.update({glyph: 600 for glyph in "afimquy"})
    advances.update({
        ".notdef": 600, "space": 100, "ellipsis": 100, "Z": 700,
        "a.narrow": 50, "f.narrow": 50, "i.narrow": 50, "y.narrow": 50, "r": 0, "s": 200,
        "J.ellipsis": 50, "KVW.ellipsis": 40,
    })
    glyphs = [".notdef", *[glyph for glyph in advances if glyph != ".notdef"]]
    cmap = {ord(glyph): glyph for glyph in glyphs if len(glyph) == 1}
    cmap.update({0x20: "space", 0x2026: "ellipsis"})
    font = FontBuilder(1000, isTTF=True)
    font.setupGlyphOrder(glyphs)
    font.setupCharacterMap(cmap)
    outlines = {}
    for glyph in glyphs:
        pen = TTGlyphPen(None)
        if glyph != "space":
            for i, point in enumerate([(0, 0), (40, 0), (40, 400), (0, 400)]):
                (pen.moveTo if i == 0 else pen.lineTo)(point)
            pen.closePath()
        outlines[glyph] = pen.glyph()
    font.setupGlyf(outlines)
    font.setupHorizontalMetrics({glyph: (advances[glyph], 0) for glyph in glyphs})
    font.setupHorizontalHeader(ascent=800, descent=-200)
    font.setupNameTable({"familyName": "Contextual Fit", "styleName": "Regular"})
    font.setupOS2(sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200)
    font.setupPost()
    font.setupHead(created=2082844800, modified=2082844800)
    font.font.recalcTimestamp = False
    addOpenTypeFeaturesFromString(font.font, """
        languagesystem DFLT dflt;
        languagesystem latn dflt;
        @Marks = [r];
        table GDEF { GlyphClassDef , , @Marks, ; } GDEF;

        lookup NarrowA { sub a by a.narrow; } NarrowA;
        lookup ContextSub { sub a' lookup NarrowA b' c' d'; } ContextSub;
        lookup ChainSub { sub e f' g h by f.narrow; } ChainSub;
        lookup ReverseSub { rsub i' j k l by i.narrow; } ReverseSub;
        lookup SpaceSub { sub y' space by y.narrow; } SpaceSub;
        feature calt {
            lookup ContextSub;
            lookup ChainSub;
            lookup ReverseSub;
            lookup SpaceSub;
        } calt;

        feature liga {
            sub J ellipsis by J.ellipsis;
            sub K V W ellipsis by KVW.ellipsis;
        } liga;

        lookup NarrowU { pos u -550; } NarrowU;
        lookup ContextPos { pos u' lookup NarrowU v' w' x'; } ContextPos;
        lookup ChainPos useExtension { pos m' -550 n o p; } ChainPos;
        lookup PairPos {
            lookupflag IgnoreMarks;
            pos q s -500;
        } PairPos;
        feature kern {
            lookup ContextPos;
            lookup ChainPos;
            lookup PairPos;
        } kern;
    """)
    font.save(path)


path = Path(__file__).parent / "text" / "ContextualFitFixture.ttf"
make_font(path)
font = hb.Font(hb.Face(path.read_bytes()))
for word, widths in {
    "abcd": (600, 700, 800, 350),
    "efgh": (100, 700, 800, 350),
    "ijkl": (600, 700, 800, 350),
    "mnop": (600, 700, 800, 350),
    "qrrs": (600, 600, 600, 300),
    "uvwx": (600, 700, 800, 350),
    "Ay ": (100, 700, 250),
    "ab\u200bcd": (600, 700, 700, 800, 350),
}.items():
    for length, expected in enumerate(widths, start=1):
        for suffix, extra in (("", 0), ("…", 100), ("Z", 700)):
            text = word[:length] + suffix
            buffer = hb.Buffer()
            buffer.add_str(text)
            buffer.guess_segment_properties()
            hb.shape(font, buffer)
            assert sum(pos.x_advance for pos in buffer.glyph_positions) == expected + extra, text

for text, expected, glyph in (("…", 100, "ellipsis"), ("J…", 50, "J.ellipsis"), ("KVW…", 40, "KVW.ellipsis")):
    buffer = hb.Buffer()
    buffer.add_str(text)
    buffer.guess_segment_properties()
    hb.shape(font, buffer)
    assert [font.glyph_to_string(info.codepoint) for info in buffer.glyph_infos] == [glyph], text
    assert sum(pos.x_advance for pos in buffer.glyph_positions) == expected, text
print(f"{path.name}: verified with HarfBuzz {hb.version_string()}")
