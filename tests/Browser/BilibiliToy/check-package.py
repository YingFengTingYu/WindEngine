"""Run against a packed WindEngine.Platforms.BilibiliToy NuGet. Only Python stdlib and .NET are needed."""
import argparse
import gzip
import hashlib
import json
import os
import subprocess
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def check(package, work, esbuild):
    work = Path(work)
    tool = work / "tools/net10.0/WindEngine.Toy.Pack.dll"
    with ZipFile(package) as package_zip:
        nuspec = package_zip.read("WindEngine.Platforms.BilibiliToy.nuspec")
        assert b"WindEngine.Platforms.Web" not in nuspec
        for entry in package_zip.namelist():
            if entry.startswith("tools/net10.0/"):
                package_zip.extract(entry, work)
            if entry.startswith(("host/", "buildTransitive/")):
                assert b"WindEngine.Platforms.Web" not in package_zip.read(entry)
    site = work / "site with spaces"
    files = work / "inventory.txt"
    output = work / "toy.zip"
    binary = b"\x00asm\x01\x00\x00\x00"
    record = hashlib.shake_256(b"sample geometry").digest(80_000)
    bundle = record + b"payload" + record + b"end"
    key = hashlib.sha256(bundle).hexdigest()
    inputs = {
        "index.html": b'<script src="app.mjs?v=2"></script>',
        "app.mjs": b'import "./wind/wind-toy.mjs";',
        "wind/wind-runtime-info.mjs": b"export const toyRuntime = null;",
        "runtime/index.mjs": b'export {test} from "./part.mjs";',
        "runtime/part.mjs": b'export const test = "runtime-payload";',
        "wind/wind-browser.mjs": b'export {test} from "./support.mjs";',
        "wind/support.mjs": b'export const test = "browser-payload";',
        "wind/wind-toy.mjs": b'const sdk = "https://example.invalid/sdk.mjs";',
        "runtime/generated/resources.g.mjs": b'export const manifest = {wasm:"game.wasm"};',
        "runtime/wasm/game.wasm": binary,
        "wind/wind-assets/catalogs.list": b"catalog",
        "wind/wind-assets/engine.catalog": b"metadata",
        "wind/wind-assets/hash.bundle": b"payload",
        f"wind/wind-assets/{key}.bundle": bundle,
        "wind/licenses/component/LICENSE": b"license"
    }

    def write(path, content):
        target = site / path
        target.parent.mkdir(exist_ok=True, parents=True)
        target.write_bytes(content)

    def run(entries, expect=None, bundle=False):
        files.write_text("\n".join(entries), encoding="utf-8")
        env = dict(os.environ)
        env.pop("WIND_TOY_ESBUILD", None)
        if bundle:
            env["WIND_TOY_ESBUILD"] = str(esbuild.resolve(strict=True))
        result = subprocess.run(["dotnet", tool, site, files, output], text=True, capture_output=True, env=env)
        if expect is None:
            assert result.returncode == 0, result.stderr
        else:
            assert result.returncode != 0 and expect in result.stderr, result.stderr
            assert output.read_bytes() == first
            assert not list(work.glob("*.tmp"))

    for name, data in inputs.items():
        write(name, data)
    write("debug.log", b"unrelated file")
    run(inputs)
    first = output.read_bytes()
    with ZipFile(output) as archive:
        assert archive.testzip() is None
        assert "debug.log" not in archive.namelist()
        assert archive.read("index.html") == b'<script src="app.js?v=2"></script>'
        assert archive.read("app.js") == b'import "./wind/wind-toy.js";'
        assert b"https://example.invalid/sdk.mjs" in archive.read("wind/wind-toy.js")
        runtime, = (name for name in archive.namelist() if name.endswith(".wasm.bin"))
        payload = archive.read(runtime)
        digest = hashlib.sha256(payload).hexdigest()
        info = archive.read("wind/wind-runtime-info.js").decode()
        assert digest in info and runtime in info and digest[:16] in runtime
        assert gzip.decompress(payload) == binary
        assert archive.read("wind/wind-assets/catalogs.bin") == b"catalog"
        assert archive.read("wind/wind-assets/engine.bin") == b"metadata"
        assert archive.read("wind/wind-assets/hash.bin") == b"payload"
        copies = json.loads(info.split("export const toyBundles = ")[1].split(";")[0])
        assert copies == {key: [len(record) + 7, 0, len(record)]}
        assert archive.read(f"wind/wind-assets/{key}.blocks.bin") == record + b"payloadend"
        assert f"wind/wind-assets/{key}.bin" not in archive.namelist()
        assert archive.read("wind/licenses/component/LICENSE.txt") == b"license"
    run(reversed(inputs))
    assert first == output.read_bytes()

    if esbuild:
        run([name for name in inputs if name != "runtime/part.mjs"], "outside the Toy publication inventory", bundle=True)
        run(inputs, bundle=True)
        with ZipFile(output) as archive:
            assert "runtime/part.js" not in archive.namelist()
            assert "wind/support.js" not in archive.namelist()
            assert b"runtime-payload" in archive.read("runtime/index.js")
            assert b"browser-payload" in archive.read("wind/wind-browser.js")
        run(inputs)
        assert first == output.read_bytes()
    run([*inputs, "../outside.js"], "relative Toy filename")
    run([*inputs, "debug.log"], "Unsupported Toy file")
    run([name for name in inputs if name != "index.html"], "Expected index.html")
    write("app.js", b"collision")
    run([*inputs, "app.js"], "Duplicate Toy path")
    write("runtime/wasm/game.wasm", b"not wasm")
    run(inputs, "Invalid WASM")
    write("runtime/wasm/game.wasm", binary)
    write("index.html", b"a" * (1024 * 1024 + 1))
    run(inputs, "index.html must not exceed")
    write("index.html", inputs["index.html"])
    with (site / "payload.bin").open("wb") as stream:
        stream.truncate(50_000_000)
    run([*inputs, "payload.bin"], "size limit")
    print("Toy ZIP layout, conversion, reproducibility and rejection checks passed.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("--esbuild", type=Path, help="Test the optional esbuild packaging path")
    args = parser.parse_args()
    with TemporaryDirectory() as tmp:
        check(args.package, tmp, args.esbuild)
