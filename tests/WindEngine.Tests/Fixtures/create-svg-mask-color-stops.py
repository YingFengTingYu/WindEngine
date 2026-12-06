"""Generate OpenType SVG mask-stop glyphs and Chrome reference pixels.

python -m pip install fonttools==4.61.1 websocket-client==1.8.0
python create-svg-mask-color-stops.py /path/to/chrome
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
    ("modern sRGB syntax uses Oklab by default", "color(srgb .2 .12 .12), color(srgb .08 .58 .94)"),
    ("explicit Display P3 keeps wide intermediate colors", "in display-p3, color(display-p3 1 .45 0), color(display-p3 .2 .4 .95)"),
    ("sRGB borrows red and alpha independently", "in srgb, rgb(none 20 40 / none), rgb(150 170 220 / 80%)"),
    ("same-space Oklab borrows both opponent channels", "in oklab, oklab(.65 none none / .9), oklab(.7 -.06 .08 / .7)"),
    ("RGB spaces carry analogous channels through color conversion", "in srgb, color(display-p3 .22 none .3 / .56), color(srgb .4 .7 .35)"),
    ("CSS Color 4 treats missing Lab opponents as an analogous set", "in oklch, lab(62% none none), oklch(.7 .12 35)"),
    ("XYZ and RGB carry analogous channels in a linear space", "in xyz-d65, color(srgb-linear .11 none .06 / .8), color(xyz-d65 .35 .57 .67)"),
    ("two missing alpha values render as zero", "in srgb, rgb(none 20 40 / none), rgb(0 100 0 / none)"),
    ("a borrowed hue takes the increasing full circle on a longer arc", "in oklch longer hue, silver, blue"),
]


def body(stops):
    direction, separator, colors = stops.partition(", ")
    gradient = f"90deg {direction}, {colors}" if direction.startswith("in ") and separator else f"90deg, {stops}"
    return f'<rect x="4" y="8" width="88" height="80" fill="white" style="mask-image:linear-gradient({gradient});mask-mode:luminance"/>'


def longer_hue_reference():
    silver = ((192 / 255 + .055) / 1.055) ** .8
    blue = (.4520137184, .3132143717, 264.0520206)
    # CSS Color 4 adds a turn to the second hue when the two hues are equal.
    # Express the arc as short segments so the reference doesn't use Chrome's tie rule.
    stops = []
    for i in range(5):
        t = i / 4
        l = silver + (blue[0] - silver) * t
        c = max(.00001, blue[1] * t)
        h = (blue[2] + 360 * t) % 360
        stops.append(f"oklch({l:.10f} {c:.10f} {h:.9f}) {100 * t:g}%")
    return body("in oklch shorter hue, " + ", ".join(stops))


def main(chrome):
    root = Path(__file__).parent
    fixtures = root / "text"
    svg = run_path(str(root / "create-svg-css-colors.py"))["svg"]
    render = run_path(str(root / "create-svg-variables.py"))["render"]
    glyphs = [body(stops) for _, stops in CASES]
    with ZipFile(fixtures / "SvgMasks.zip") as template:
        font = TTFont(BytesIO(template.read("SvgMaskLayers.ttf")), recalcTimestamp=False)
    font["SVG "].docList = [SVGDocument(svg(enumerate(glyphs, 1)), 1, len(glyphs), True)]
    stream = BytesIO()
    font.save(stream)

    # Lab's D50 neutral converts to the same relative luminance in D65. In Oklab
    # its lightness is the cube root of that luminance, (62 + 16) / 116. Use the
    # equivalent carried-forward chroma and hue for Chrome versions without it.
    references = [text.replace("lab(62% none none)", "oklch(.6724137931 .12 35)") for text in glyphs]
    references[-1] = longer_hue_reference()
    with TemporaryDirectory() as temporary:
        documents = (svg([(i, text)], reference=True) for i, text in enumerate(references, 1))
        pixels = list(render(chrome, Path(temporary), documents))
    assert len(pixels) == len(glyphs)
    with ZipFile(fixtures / "SvgMaskColorStops.zip", "w") as archive:
        def write(name, data):
            archive.writestr(ZipInfo(name), data, compress_type=ZIP_DEFLATED)
        write("SvgMaskColorStops.ttf", stream.getvalue())
        for i, rgba in enumerate(pixels, 1):
            write(f"{i}.rgba", rgba)
        write("source.txt", "WindEngine-authored SVG with Chrome 96×96 premultiplied RGBA references.\n"
              "The Lab analogous-set example supplies the equivalent Oklch endpoint to Chrome.\n"
              "The equal-hue longer arc uses four explicit shorter arcs in the reference.\n"
              + "\n".join(f"{i}. {label}" for i, (label, _) in enumerate(CASES, 1)) + "\n")


if __name__ == "__main__":
    main(sys.argv[1])
