"""Build the SVG stylesheet fixture with fontTools and headless Chrome.

python -m pip install fonttools==4.61.1
python tests/WindEngine.Tests/Fixtures/create-svg-styles.py path/to/chrome
"""

from base64 import b64decode, b64encode
from io import BytesIO
import json
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

from fontTools.ttLib import TTFont
from fontTools.ttLib.tables.S_V_G_ import SVGDocument


FIRST = """
    /* The brace and semicolon in this comment are not CSS delimiters: }; */
    rect.basic { fill: #2791d2; }
    rect.basic.accent { fill: #1dc578; }
    #marked { fill: #da641a; }
    #glyph1 .basic.accent { fill: #26b446; }
    #glyph1 #marked { fill: #da641a; }
    #glyph1 rect.basic.accent { fill: #8035c0; }

    .outer > .mid rect.live { fill: #28a992; }
    .outer > rect.live { fill: #ec2020; }
    .outer polygon.quiet, .outer rect.quiet { fill: #358ef1; }
    .outer rect.Quiet { fill: #b4eb40; }

    .season { fill: #c02038; }
    .priority { fill: #1f93e3 !important; FILL: #1b2b3b; }
    #strong { fill: #77a900 ! important; }
    #stronger { fill: #ffd500 !important; }
    @media print { .season { fill: #ff0000 !important; } }

    .family { fill: currentColor; color: #2cae78; fill-opacity: .65; stroke: #312691; stroke-width: 2px; }
    .sibling { color: #f2951e; }
    .inherit { fill: inherit; stroke-width: inherit; fill-opacity: unset; }
    .reset { fill-opacity: initial; fill: initial; stroke: initial; }
    .skip { display: none; }
    .dim { opacity: .65; }

    defs.inks { color: #297ddb; }
    linearGradient.shared stop { stop-color: currentColor; }
    .shared .last { stop-opacity: .6; color: #e73260; }
    #glyph5 .clipped { fill: url('#ramp'); clip-path: url("#edge"); }

    .fragment { mask: url('#narrow') !important; }
    .layered { mask-image: linear-gradient(black, black); mask-size: 15px 19px; mask-repeat: no-repeat; }
    #shorthand { mask: linear-gradient(black, black); }
    .resize { mask: linear-gradient(black, black) left top / 12px 12px no-repeat !important; }
    .use { fill: #3549c9; }
    defs > .component .part { fill: currentColor; }
    .label .component .part { fill: red; }
    .component .own { fill: currentColor; }
"""

SECOND = """
    .season { fill: #fa8c24; }
    .priority { fill: #cc4699; }
    #strong { fill: #eb6f21 !IMPORTANT; }
    #shorthand { mask-position: right bottom; }
    .resize { mask-size: 29px 21px !important; }
"""

CASES = [
    ("Presentation attributes, type and class compounds, ID specificity and inline styles", """
        <rect x="8" y="10" width="24" height="42" fill="#933649" class="basic"/>
        <rect x="34" y="10" width="24" height="42" fill="#933649" class="accent basic" id="marked"/>
        <rect x="60" y="10" width="24" height="42" fill="#933649" class="basic accent" style="fill:#7452bd"/>
        <rect x="8" y="55" width="76" height="18" fill="#933649"/>
    """),
    ("Descendant and child matches, selector lists and case-sensitive class names", """
        <g class="outer">
            <g class="mid"><g><g class="mid"><rect class="live" x="8" y="10" width="28" height="42"/></g></g></g>
            <g><rect class="quiet" x="40" y="10" width="42" height="24"/><rect class="Quiet" x="40" y="36" width="42" height="16"/></g>
        </g>
    """),
    ("Two style blocks, equal specificity, and stylesheet versus inline importance", """
        <rect x="8" y="10" width="18" height="44" class="season"/>
        <rect x="28" y="10" width="18" height="44" class="priority" style="fill:#57930d"/>
        <rect x="48" y="10" width="18" height="44" class="priority" id="strong" style="fill:#57930d"/>
        <rect x="68" y="10" width="18" height="44" class="priority" id="stronger"
              style="fill:#10704d ! /* inline priority */ important; fill:#f83724"/>
    """),
    ("Inherited currentColor and stroke, explicit initial and unset, display and opacity", """
        <g class="family dim">
            <rect x="10" y="12" width="24" height="42"/>
            <rect x="37" y="12" width="24" height="42" class="sibling inherit"/>
            <rect x="64" y="12" width="20" height="42" class="reset"/>
            <rect x="10" y="58" width="74" height="23" class="skip" fill="#f3c131"/>
        </g>
    """),
    ("Stylesheet gradient stops inherit color in defs, and a stylesheet clip-path limits paint", """
        <rect x="8" y="10" width="72" height="56" class="clipped" fill="#b06521" style="color:red" />
    """),
    ("Important stylesheet shorthand overrides normal inline mask-image and a presentation reference", """
        <rect x="8" y="10" width="72" height="56" class="fragment" fill="#e88421"
              mask="url(#wide)" style="mask-image:url(#wide); opacity:.82"/>
    """),
    ("Shorthand resets weaker longhands, with a later same-specificity mask-position", """
        <rect x="8" y="10" width="72" height="56" id="shorthand" class="layered" fill="#3a9dde"/>
    """),
    ("Equal-specificity important longhand overrides a shorthand, with a quoted PNG data URL", """
        <rect x="8" y="10" width="72" height="56" class="resize" fill="#77a620"
            style='mask-image:url("data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4////fwAJ+wP9KobjigAAAABJRU5ErkJggg==") !important; fill-opacity:.72'/>
    """),
    ("Same-document use starts a selector scope and inherits paint from use", """
        <g class="label"><use href="#bit" class="use" style="color:#9d3ee5"/></g>
    """),
]

DEFS = """
    <style type="text/css"><![CDATA[SHEET]]></style>
    <linearGradient id="ramp" class="shared">
        <stop offset="0"/><stop class="last" offset="1"/>
    </linearGradient>
    <clipPath id="edge"><rect x="14" y="20" width="55" height="34"/></clipPath>
    <mask id="wide" mask-type="alpha"><rect width="96" height="96"/></mask>
    <mask id="narrow" mask-type="alpha"><rect x="18" y="12" width="32" height="42"/></mask>
    <g id="bit" class="component">
        <rect x="8" y="12" width="32" height="46" class="part"/>
        <rect x="44" y="12" width="32" height="46" class="part own"/>
    </g>
""".replace("SHEET", SECOND)


def svg(glyphs, reference=False):
    viewport = 'width="96" height="96" viewBox="0 -1000 1500 1500"' if reference else 'width="1500" height="1500"'
    groups = "".join(
        f'<g id="glyph{i}" transform="translate(0 -1000) scale(15.625)">{body}</g>'
        for i, body in glyphs
    )
    return (f'<svg xmlns="http://www.w3.org/2000/svg" {viewport}>'
            f'<style><![CDATA[{FIRST}]]></style><defs class="inks">{DEFS}</defs>{groups}</svg>')


def render(chrome, directory):
    images = [b64encode(svg([(i, body)], reference=True).encode()).decode()
              for i, (_, body) in enumerate(CASES, 1)]
    page = directory / "references.html"
    script = """
        <pre id="data"></pre><script>
            (async () => {
                const canvas = document.createElement("canvas");
                canvas.width = canvas.height = 96;
                const ctx = canvas.getContext("2d");
                const output = [];
                for (const svg of IMAGES) {
                    const image = new Image();
                    image.src = "data:image/svg+xml;base64," + svg;
                    await image.decode();
                    ctx.clearRect(0, 0, 96, 96);
                    ctx.drawImage(image, 0, 0);
                    const rgba = ctx.getImageData(0, 0, 96, 96).data;
                    output.push(btoa(String.fromCharCode(...rgba)));
                }
                document.getElementById("data").textContent = JSON.stringify(output);
            })().catch(error => document.getElementById("data").textContent = error);
        </script>
    """
    page.write_text(script.replace("IMAGES", json.dumps(images)), encoding="utf-8")
    process = subprocess.run(
        [chrome, "--headless", "--disable-gpu", "--no-first-run", "--disable-extensions",
         f"--user-data-dir={directory / 'chrome'}", "--virtual-time-budget=8000", "--dump-dom", page.as_uri()],
        capture_output=True, check=True, timeout=40, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
    )
    output = re.search(r'<pre id="data">([^<]*)</pre>', process.stdout.decode()).group(1)
    for encoded in json.loads(output):
        pixels = bytearray(b64decode(encoded))
        for at in range(0, len(pixels), 4):
            for channel in range(3):
                pixels[at + channel] = (pixels[at + channel] * pixels[at + 3] + 127) // 255
        yield pixels


def main(chrome):
    fixtures = Path(__file__).parent / "text"
    with ZipFile(fixtures / "SvgMasks.zip") as template:
        font = TTFont(BytesIO(template.read("SvgMaskLayers.ttf")), recalcTimestamp=False)
    document = svg((i, body) for i, (_, body) in enumerate(CASES, 1))
    font["SVG "].docList = [SVGDocument(document, 1, len(CASES), True)]
    stream = BytesIO()
    font.save(stream)
    with TemporaryDirectory() as temporary:
        references = list(render(chrome, Path(temporary)))
    assert len(references) == len(CASES) and all(sum(r[3::4]) > 200 * 255 for r in references)
    with ZipFile(fixtures / "SvgStyles.zip", "w") as archive:
        def write(name, data):
            archive.writestr(ZipInfo(name), data, compress_type=ZIP_DEFLATED)
        write("SvgStyles.ttf", stream.getvalue())
        for i, pixels in enumerate(references, 1):
            write(f"{i}.rgba", pixels)
        write("source.txt", "WindEngine-authored SVG and CSS with Chrome 96x96 premultiplied RGBA references.\n"
              + "\n".join(f"{i}. {label}" for i, (label, _) in enumerate(CASES, 1)) + "\n")


if __name__ == "__main__":
    main(sys.argv[1])
