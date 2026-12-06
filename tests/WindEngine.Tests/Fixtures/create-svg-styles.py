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


FIRST = r"""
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

    #glyph10 [data-present] { fill: #2791d2; }
    #glyph10 [data-eq="blue" i] { fill: #1dc578; }
    #glyph10 [data-word~=part] { fill: #c22580; }
    #glyph10 [data-language|=en] { fill: #3a65dd; }
    #glyph10 [data-edge^=begin][data-edge$=end] { fill: #e79d38; }
    #glyph10 [data-cue*="MID" i] { fill: #da641a; }
    #glyph10 [data-str="a]b,\"c"].badge\+part { fill: #943bdc; }
    #glyph10 [*|lang=fr] { fill: #77a956; }
    #glyph10 [|lang=fr], #glyph10 [data-cue^=""], #glyph10 [data-eq="Ä" i] { fill: red !important; }

    #glyph11 .start + g > rect { fill: #2071bd; }
    #glyph11 .start ~ .late rect { fill: #cb348d; }
    #glyph11 .outer > .start ~ .late > g > rect.extra { fill: #51ad47; }
    #glyph11 .late + .neighbor rect { fill: #f09823; }
    #glyph11 .start + .late rect { fill: red !important; }

    #glyph12 .structural rect:first-child { fill: #a637c2; }
    #glyph12 .structural rect:nth-of-type(2n) { fill: #51ad47; }
    #glyph12 .structural rect:nth-child(even) { fill: #f09823; }
    #glyph12 .structural rect:nth-last-of-type(1):last-child { fill: #2071bd; }
    #glyph12 .only-child rect:only-child { fill: #d14176; }
    #glyph12 .only-type rect:only-of-type { fill: #8b4ac8; }

    #glyph13 .empty:empty { fill: #0e91d0; }
    #glyph13 .empty { fill: #e88210; }
    #glyph13 .filtered :nth-child(2 of .pick, #unused) { fill: #d9288e; }
    #glyph13 .filtered :nth-last-child(-n + 1 of .pick) { fill: #2a855d; }
    #glyph13 .filtered .pick.weighted { fill: #694fca; }

    #glyph14 :is(.logical-is, #unused) { fill: #7f33be; }
    #glyph14 .logical-not:not(.excluded, #unused) { fill: #c87622; }
    #glyph14 .low.winner { fill: #2889d0; }
    #glyph14 :where(#where) { fill: #57bd30; }
    #glyph14 :is(.forgiving, :unknown-pseudo()) { fill: #34a569; }
    #glyph14 rect.not-invalid:not(.excluded, :unknown-pseudo()) { fill: red !important; }
    #glyph14 :unknown-pseudo(), #glyph14 .invalid-list { fill: red !important; }

    #clone-neighbor + #clone-edges { fill: red !important; }
    #clone-edges:only-child > rect:first-of-type { fill: #226fb5; }
    #clone-edges .clone-first + rect:last-child { fill: currentColor; }
    #clone-edges:not(:first-child) > rect { fill: red !important; }
    :root #clone-edges .clone-first ~ rect { fill: red !important; }
    :root #glyph15 > .root-match { fill: #26ab60; }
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
    ("Attribute presence, operators, ASCII flags, namespaces and quoted or escaped tokens", """
        <rect x="8" y="10" width="18" height="24" data-present=""/>
        <rect x="28" y="10" width="18" height="24" data-eq="bLuE"/>
        <rect x="48" y="10" width="18" height="24" data-word="apart part partial"/>
        <rect x="68" y="10" width="18" height="24" data-language="en-GB"/>
        <rect x="8" y="37" width="18" height="24" data-edge="begin-end"/>
        <rect x="28" y="37" width="18" height="24" data-eq="ä" data-cue="pre-Mid-post"/>
        <rect x="48" y="37" width="18" height="24" data-str="a]b,&quot;c" class="badge+part"/>
        <rect x="68" y="37" width="18" height="24" xml:lang="fr"/>
    """),
    ("Adjacent and general element siblings mixed with children and descendants", """
        <g class="outer">
            <rect class="start" x="8" y="10" width="14" height="48" fill="#6c44ad"/>
            <!-- Comments and whitespace are not siblings for combinator matching. -->
            <g><rect x="24" y="10" width="14" height="48"/></g>
            <g class="late"><g>
                <rect x="40" y="10" width="14" height="48"/>
                <rect x="56" y="10" width="14" height="48" class="extra"/>
            </g></g>
            <g class="neighbor"><rect x="72" y="10" width="14" height="48"/></g>
        </g>
    """),
    ("First, last, only and An+B count element children or same-type element siblings", """
        <g class="structural">
            <rect x="8" y="10" width="18" height="24"/>
            <desc>an intervening non-rect element</desc>
            <rect x="28" y="10" width="18" height="24"/>
            <rect x="48" y="10" width="18" height="24"/>
            <rect x="68" y="10" width="18" height="24"/>
        </g>
        <g class="only-child"><rect x="8" y="37" width="36" height="24"/></g>
        <g class="only-type"><desc>another sibling</desc><rect x="48" y="37" width="38" height="24"/></g>
    """),
    ("Filtered nth-child counting and specificity, plus empty elements with comments and whitespace", """
        <g class="filtered">
            <rect class="pick weighted" x="8" y="10" width="18" height="24"/>
            <rect x="28" y="10" width="18" height="24" fill="#277bb5"/>
            <rect class="pick weighted" x="48" y="10" width="18" height="24"/>
            <rect class="pick" x="68" y="10" width="18" height="24"/>
        </g>
        <rect class="empty" x="8" y="37" width="36" height="24"><!-- comment only --></rect>
        <rect class="empty" x="48" y="37" width="38" height="24"> </rect>
    """),
    ("Logical selector specificity includes the highest branch and zero for where", """
        <rect class="logical-is low winner" x="8" y="10" width="24" height="24"/>
        <rect class="logical-not low winner" x="35" y="10" width="24" height="24"/>
        <rect id="where" class="low winner" x="62" y="10" width="24" height="24"/>
        <rect class="forgiving not-invalid invalid-list" x="8" y="37" width="36" height="24"/>
        <rect class="logical-not low winner excluded" x="48" y="37" width="38" height="24"/>
    """),
    ("Use clone limits sibling and structural selectors while keeping its internal children", """
        <use href="#clone-edges" style="color:#cc518c; fill:#459b50"/>
        <rect class="root-match" x="8" y="38" width="70" height="21" />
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
    <rect id="clone-neighbor" width="1" height="1"/>
    <g id="clone-edges">
        <rect x="8" y="10" width="32" height="24" class="clone-first"/>
        <rect x="45" y="10" width="33" height="24"/>
    </g>
""".replace("SHEET", SECOND)


def svg(glyphs, reference=None):
    viewport = 'width="96" height="96" viewBox="0 -1000 1500 1500"' if reference is not None else 'width="1500" height="1500"'
    groups = []
    for i, body in glyphs:
        display = ' style="display:none"' if reference is not None and reference != i else ""
        groups.append(f'<g id="glyph{i}" transform="translate(0 -1000) scale(15.625)"{display}>{body}</g>')
    return (f'<svg xmlns="http://www.w3.org/2000/svg" {viewport}>'
            f'<style><![CDATA[{FIRST}]]></style><defs class="inks">{DEFS}</defs>{"".join(groups)}</svg>')


def render(chrome, directory):
    glyphs = [(i, body) for i, (_, body) in enumerate(CASES, 1)]
    images = [b64encode(svg(glyphs, reference=i).encode()).decode() for i, _ in glyphs]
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
    capture = directory / "capture.html"
    with capture.open("wb") as stdout:
        try:
            subprocess.run(
                [chrome, "--headless", "--disable-gpu", "--no-first-run", "--disable-extensions",
                 f"--user-data-dir={directory / 'chrome'}", "--virtual-time-budget=8000", "--dump-dom", page.as_uri()],
                stdout=stdout, stderr=subprocess.DEVNULL, check=True, timeout=15,
                creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
            )
        except subprocess.TimeoutExpired:
            # Chromium on Windows can keep the process alive after writing the complete DOM.
            pass
    output = re.search(r'<pre id="data">([^<]*)</pre>', capture.read_text(encoding="utf-8"))
    if output is None or not output.group(1):
        raise RuntimeError("Chrome did not write the raster reference data.")
    for encoded in json.loads(output.group(1)):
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
    with TemporaryDirectory(ignore_cleanup_errors=True) as temporary:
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
