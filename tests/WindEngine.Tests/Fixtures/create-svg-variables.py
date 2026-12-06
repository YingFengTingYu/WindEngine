"""Build a CSS variable SVG glyph fixture and standalone Chrome references.

python -m pip install fonttools==4.61.1 websocket-client==1.8.0
python tests/WindEngine.Tests/Fixtures/create-svg-variables.py path/to/chrome
"""

from base64 import b64decode, b64encode
from io import BytesIO
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from time import monotonic, sleep
from urllib.request import urlopen
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

from fontTools.colorLib.builder import buildCPAL
from fontTools.ttLib import TTFont
from fontTools.ttLib.tables.S_V_G_ import SVGDocument
from websocket import create_connection


CASES = [
    ("Case-sensitive names, nested rgb substitution, and nested fallbacks", """
        <rect x="8" y="10" width="24" height="52" fill="var(--Accent)"/>
        <rect x="34" y="10" width="24" height="52" style="fill:rgb(VAR(--channels))"/>
        <rect x="60" y="10" width="24" height="52" style="fill:var(--ACCENT, var(--missing, var(--accent)))"/>
    """),
    ("Inherited custom properties have already computed on their defining element", """
        <g style="--local: #9542ce">
            <rect x="8" y="10" width="36" height="52" fill="var(--alias)"/>
            <rect x="46" y="10" width="36" height="52" fill="var(--local)"/>
        </g>
    """),
    ("Cascade, importance, source order and CSS-wide keywords", """
        <g style="--theme:#1399d5">
            <rect x="8" y="10" width="18" height="52" class="priority"
                style="--theme:red; fill:var(--theme)"/>
            <rect x="27" y="10" width="18" height="52" class="priority"
                style="--theme:#785ad5 !important; fill:var(--theme)"/>
            <rect x="46" y="10" width="18" height="52"
                style="--theme:unset; fill:var(--theme)"/>
            <rect x="65" y="10" width="18" height="52"
                style="--theme:initial; fill:var(--theme, #ec861a)"/>
        </g>
    """),
    ("Circular and self-referential variables use fallback colors", """
        <g style="--a:var(--b); --b:var(--a); --c:var(--b);
                  --self:var(--self); --outside:var(--a,#7175e4)">
            <rect x="8" y="10" width="24" height="52" fill="var(--c,#699921)"/>
            <rect x="34" y="10" width="24" height="52" fill="var(--self,#1ec2b1)"/>
            <rect x="60" y="10" width="24" height="52" fill="var(--outside)"/>
        </g>
    """),
    ("Invalid computed paint inherits and adjacent tokens cannot form a dimension", """
        <g fill="#26a9b6" stroke="#572c8d" stroke-width="2" style="--number:11; --empty:">
            <rect x="10" y="10" width="24" height="46" fill="#ef4628"
                style="fill:var(--absent); stroke-width:var(--number)px"/>
            <rect x="38" y="10" width="22" height="46" style="fill:var(--number,red)"/>
            <rect x="64" y="10" width="20" height="46" style="fill:var(--empty,red)"/>
        </g>
    """),
    ("Same-document use instances inherit independently and skip source ancestors", """
        <g style="--instance:#4b58db"><use href="#component" style="--instance:#cf7221"/></g>
        <g style="--instance:#22a275"><use href="#component" x="43"/></g>
    """),
    ("Image, size, position and repeat use separate custom properties", """
        <rect x="8" y="10" width="72" height="56" fill="#2793d2" class="mask"
              style="--target-size:38px 28px; --target-position:right bottom"/>
    """),
    ("Shorthand and longhand variable substitution preserve cascade priority and initial values", """
        <rect x="8" y="10" width="72" height="27" fill="#49bd61" class="shorthand"
              style="mask-size:var(--target-size) !important; --target-size:31px 13px"/>
        <rect x="8" y="41" width="72" height="27" fill="#d6587d" class="shorthand"
              style="mask-size:var(--invalid, bad-value) !important"/>
    """),
    ("Variable gradient stops and CPAL color aliases, fallback and authored override", """
        <rect x="8" y="10" width="76" height="28" fill="url(#shade)"/>
        <rect x="8" y="44" width="24" height="23" fill="var(--color0)"/>
        <rect x="34" y="44" width="24" height="23" fill="var(--Color0, #963dcc)"/>
        <rect x="60" y="44" width="24" height="23" fill="var(--color0)" style="--color0:#5b3481"/>
    """),
    ("Variable mask-image fallback can contain a quoted PNG data URL", """
        <rect x="8" y="10" width="72" height="56" fill="#dda534" style='--data:
          url("data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4////fwAJ+wP9KobjigAAAABJRU5ErkJggg==");
          mask:var(--unset, var(--data)) center / 30px 26px no-repeat'/>
    """),
]

STYLE = """
    svg { --Accent:#ee6747; --accent:#2d9d71; --channels:32 115 215;
          --local:#d98516; --alias:var(--local); --mask:linear-gradient(white,white) }
    .priority { --theme:#13c2a1 !important; }
    rect.priority { --theme:#d81f73 !important; }
    rect.priority { --theme:#b72c8b !important; }
    .mask { mask-image:var(--mask); mask-size:var(--target-size,20px 20px);
            mask-position:var(--target-position); mask-repeat:var(--repeat,no-repeat); }
    .shorthand { --whole:var(--mask) left top / 15px 12px no-repeat;
                 mask:var(--whole) !important; }
    .stop { stop-color:var(--stop, var(--color0)); stop-opacity:var(--alpha,.85); }
"""

DEFS = """
    <g style="--instance:#f00000" id="original-parent">
        <g id="component">
            <rect x="8" y="10" width="32" height="37" fill="var(--instance)"/>
            <use href="#inside" style="--instance:#19b6a3"/>
        </g>
    </g>
    <rect id="inside" x="8" y="49" width="32" height="13" fill="var(--instance)"/>
    <linearGradient id="shade">
        <stop offset="0" class="stop"/>
        <stop offset="1" class="stop" style="--stop:#f38c19; --alpha:.58"/>
    </linearGradient>
"""


def svg(glyphs, reference=False):
    viewport = ('width="96" height="96" viewBox="0 -1000 1500 1500" style="--color0:#1b9cca"'
                if reference else 'width="1500" height="1500"')
    groups = "".join(f'<g id="glyph{i}" transform="translate(0 -1000) scale(15.625)">{body}</g>' for i, body in glyphs)
    return (f'<svg xmlns="http://www.w3.org/2000/svg" {viewport}>'
            f'<style><![CDATA[{STYLE}]]></style><defs>{DEFS}</defs>{groups}</svg>')


def render(chrome, directory, documents):
    images = [b64encode(document.encode()).decode() for document in documents]
    script = """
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
                output.push(btoa(String.fromCharCode(...ctx.getImageData(0, 0, 96, 96).data)));
            }
            return output;
        })()
    """
    profile = directory / "chrome"
    process = subprocess.Popen(
        [chrome, "--headless", "--disable-gpu", "--no-first-run", "--disable-extensions",
         f"--user-data-dir={profile}", "--remote-debugging-port=0", "about:blank"],
        stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
    )
    try:
        port_file = profile / "DevToolsActivePort"
        deadline = monotonic() + 60
        while not port_file.exists():
            if process.poll() is not None or monotonic() >= deadline:
                raise RuntimeError("Chrome did not open its DevTools port")
            sleep(.1)
        port = port_file.read_text().splitlines()[0]
        with urlopen(f"http://127.0.0.1:{port}/json/list", timeout=10) as response:
            target = next(page for page in json.load(response) if page["type"] == "page")
        ws = create_connection(target["webSocketDebuggerUrl"], suppress_origin=True, timeout=60)
        try:
            ws.send(json.dumps({"id": 1, "method": "Runtime.evaluate", "params": {
                "expression": script.replace("IMAGES", json.dumps(images)), "awaitPromise": True, "returnByValue": True,
            }}))
            result = json.loads(ws.recv())
            output = result["result"]["result"]["value"]
            ws.send(json.dumps({"id": 2, "method": "Browser.close"}))
        finally:
            ws.close()
    finally:
        try:
            process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
    for encoded in output:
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
    font["CPAL"] = buildCPAL([[(27 / 255, 156 / 255, 202 / 255, 1)]])
    stream = BytesIO()
    font.save(stream)
    with TemporaryDirectory() as temporary:
        documents = (svg([(i, body)], reference=True) for i, (_, body) in enumerate(CASES, 1))
        references = list(render(chrome, Path(temporary), documents))
    assert len(references) == len(CASES) and all(sum(r[3::4]) > 200 * 255 for r in references)
    with ZipFile(fixtures / "SvgVariables.zip", "w") as archive:
        def write(name, data):
            archive.writestr(ZipInfo(name), data, compress_type=ZIP_DEFLATED)
        write("SvgVariables.ttf", stream.getvalue())
        for i, pixels in enumerate(references, 1):
            write(f"{i}.rgba", pixels)
        write("source.txt", "WindEngine-authored SVG and CSS, with Chrome 96x96 premultiplied RGBA references. "
              "The browser receives the same CPAL color through an equivalent root declaration. "
              "Direct cycles use the Chrome reference. Dedicated tests cover unused fallback edges under "
              "the published CSS Variables Level 1 Candidate Recommendation. Chrome 158 and the CSSWG "
              "editor's draft resolve fallbacks lazily.\n"
              + "\n".join(f"{i}. {label}" for i, (label, _) in enumerate(CASES, 1)) + "\n")


if __name__ == "__main__":
    main(sys.argv[1])
