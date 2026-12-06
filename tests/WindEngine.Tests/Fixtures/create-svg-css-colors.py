"""Build the imported SVG glyph fixture with Chrome pixel references.

python -m pip install fonttools==4.61.1 websocket-client==1.8.0
python create-svg-css-colors.py /path/to/chrome
"""

from io import BytesIO
from pathlib import Path
from runpy import run_path
from tempfile import TemporaryDirectory
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo
import sys

from fontTools.ttLib import TTFont
from fontTools.ttLib.tables.S_V_G_ import SVGDocument


CASES = [
    ("legacy HSL and HSLA", ["hsl(120, 75%, 40%)", "hsla(240deg, 80%, 50%, .5)", "hsl(-.5turn, 70%, 38%, 60%)"]),
    ("modern HSL units and numeric channels", ["hsl(210 90 45 / 75%)", "hsl(180grad 75% 60%)", "hsl(3.14rad 90% 40%)"]),
    ("HWB, gray normalization and absent channels", ["hwb(.75turn 12% 24% / .8)", "hwb(0 75% 50%)", "hwb(none none 35%)"]),
    ("CSS math and color keywords", ["hsl(calc(.5turn - 30deg) calc(80% - 5%) 45% / calc(25% + 30%))", "hsl(45 -25% 40%)", "rebeccapurple"]),
    ("modern rgb with absent channels", ["rgb(none 90 190 / 50%)", "rgba(40% 25 160 / calc(.25 + .25))", "rgb(40% 20% 60% / 100%)"]),
    ("CIE Lab and LCH", ["lab(60% 16% -8% / 68%)", "lch(63 27 2rad / .8)", "lab(calc(50% + 15%) 12 -35)"]),
    ("Oklab and Oklch", ["oklab(69% 10% -12%)", "oklch(.68 27% .54turn / 70%)", "oklch(56% -4% none)"]),
    ("encoded and linear RGB", ["color(srgb .4 .2 .6 / .7)", "color(srgb-linear 20% 25% 40%)", "color(display-p3 .54 .33 .25)"]),
    ("linear Display P3, Adobe RGB and ProPhoto RGB", ["color(display-p3-linear .27 .18 .39)", "color(a98-rgb .58 .29 .50)", "color(prophoto-rgb .52 .45 .31)"]),
    ("Rec. 2020 and both XYZ white points", ["color(rec2020 .66 .31 .46)", "color(xyz .33 .31 .43)", "color(xyz-d50 .41 .36 .17)"]),
    ("sRGB output for extended range and missing coordinates", ["color(display-p3 .8 .1 .04)", "color(srgb-linear 1.2 .15 -.12)", "color(srgb none .52 .4 / .8)"]),
]


def stripes(colors):
    return "".join(f'<rect x="{8 + 28 * i}" y="8" width="24" height="80" fill="{color}"/>'
                   for i, color in enumerate(colors))


CASCADE = """
<style><![CDATA[
    .sample { --ink:hsl(.75turn 70% 45%); color:var(--ink); fill:currentColor; stroke:hwb(80 5% 15% / 70%); }
]]></style>
<defs><linearGradient id="wash"><stop stop-color="hsl(220 65% 40%)"/>
    <stop offset="1" stop-color="hwb(170 20% 15% / 50%)"/></linearGradient></defs>
<rect class="sample" x="11" y="11" width="26" height="74" stroke-width="6"/>
<rect x="44" y="8" width="44" height="80" fill="url(#wash)"/>
"""


def svg(glyphs, reference=False):
    viewport = 'width="96" height="96" viewBox="0 -1000 1500 1500"' if reference else 'width="1500" height="1500"'
    groups = "".join(f'<g id="glyph{i}" transform="translate(0 -1000) scale(15.625)">{body}</g>' for i, body in glyphs)
    if reference:
        # Chrome 158 uses the video transfer curve for this Rec. 2020 literal.
        # Rasterize the equivalent D65 XYZ computed with CSS Color 4's BT.1886 EOTF.
        primaries = (
            (63426534 / 99577255, 20160776 / 139408157, 47086771 / 278816314),
            (26158966 / 99577255, 472592308 / 697040785, 8267143 / 139408157),
            (0, 19567812 / 697040785, 295819943 / 278816314),
        )
        linear = [channel ** 2.4 for channel in (.66, .31, .46)]
        xyz = " ".join(f"{sum(a * b for a, b in zip(row, linear)):.10f}" for row in primaries)
        groups = groups.replace("color(rec2020 .66 .31 .46)", f"color(xyz-d65 {xyz})")
    return f'<svg xmlns="http://www.w3.org/2000/svg" {viewport}>{groups}</svg>'


def main(chrome):
    root = Path(__file__).parent
    fixtures = root / "text"
    render = run_path(str(root / "create-svg-variables.py"))["render"]
    glyphs = [stripes(colors) for _, colors in CASES] + [CASCADE]
    with ZipFile(fixtures / "SvgMasks.zip") as template:
        font = TTFont(BytesIO(template.read("SvgMaskLayers.ttf")), recalcTimestamp=False)
    font["SVG "].docList = [SVGDocument(svg(enumerate(glyphs, 1)), 1, len(glyphs), True)]
    stream = BytesIO()
    font.save(stream)
    with TemporaryDirectory() as temporary:
        documents = (svg([(i, body)], reference=True) for i, body in enumerate(glyphs, 1))
        references = list(render(chrome, Path(temporary), documents))
    assert len(references) == len(glyphs)
    with ZipFile(fixtures / "SvgCssColors.zip", "w") as archive:
        archive.writestr(ZipInfo("SvgCssColors.ttf"), stream.getvalue(), compress_type=ZIP_DEFLATED)
        for i, pixels in enumerate(references, 1):
            archive.writestr(ZipInfo(f"{i}.rgba"), pixels, compress_type=ZIP_DEFLATED)
        labels = [label for label, _ in CASES] + ["CSS variables, currentColor, stroke and SVG gradient stops"]
        archive.writestr(ZipInfo("source.txt"), "WindEngine-authored SVG with Chrome 96×96 premultiplied RGBA references.\n"
                         "The Rec. 2020 swatch uses the equivalent D65 XYZ calculated from CSS Color 4 in the browser reference.\n"
                         + "\n".join(f"{i}. {label}" for i, label in enumerate(labels, 1)) + "\n", compress_type=ZIP_DEFLATED)


if __name__ == "__main__":
    main(sys.argv[1])
