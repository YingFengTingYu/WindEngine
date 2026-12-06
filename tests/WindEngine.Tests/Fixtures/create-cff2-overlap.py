from pathlib import Path

from fontTools.fontBuilder import FontBuilder
from fontTools.misc.psCharStrings import T2CharString

font = FontBuilder(2048, isTTF=False)
font.setupGlyphOrder([".notdef", "A", "B"])
font.setupCharacterMap({65: "A", 66: "B"})
font.setupHorizontalMetrics({".notdef": (1280, 0), "A": (2048, 160), "B": (2048, 160)})
font.setupHorizontalHeader(ascent=1536, descent=-512)
font.setupNameTable({"familyName": "CFF2 Overlap Fixture", "styleName": "Regular"})
font.setupOS2(sTypoAscender=1536, sTypoDescender=-512, usWinAscent=1536, usWinDescent=512)
font.setupPost()
font.setupFvar([("wght", 400, 400, 900, "Weight")], [])

# The second copy of A's rectangle moves right by four pixels at wght=900
# when rendered at 16 ppem. Its fractional top edge still overlaps the first
# rectangle. B is a separate control with a clockwise cutout.
rectangle = [1280, 1440, -1280, "hlineto"]
font.setupCFF2({
    ".notdef": T2CharString(program=[]),
    "A": T2CharString(program=[
        160, "hmoveto", *rectangle,
        0, 512, 1, "blend", -1440, "rmoveto", *rectangle,
    ]),
    "B": T2CharString(program=[
        160, "hmoveto", *rectangle,
        352, -928, "rmoveto", 512, 576, -512, "vlineto",
    ]),
}, regions=[{"wght": (0, 1, 1)}])
font.font.recalcTimestamp = False
font.font["head"].created = font.font["head"].modified = 2082844800
font.save(Path(__file__).parent / "text" / "Cff2OverlapFixture.otf")
