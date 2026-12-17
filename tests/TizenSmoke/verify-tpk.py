"""Audit the real Hello TPK, not just its project references."""
import hashlib
import json
import sys
from pathlib import Path, PurePosixPath
from xml.etree import ElementTree
from zipfile import ZipFile

root = Path(__file__).resolve().parents[2]
game = ElementTree.parse(root / "samples/Hello/Application.props")
shared = ElementTree.parse(root / "samples/SampleApplication.props")
with ZipFile(sys.argv[1]) as tpk:
    bad = tpk.testzip()
    if bad:
        raise SystemExit(f"TPK CRC failed: {bad}")
    names = [item.filename for item in tpk.infolist() if not item.is_dir()]
    assert len(names) == len(set(names)), "duplicate ZIP entries"
    for name in names:
        leaf = PurePosixPath(name).name.lower()
        assert not leaf.startswith(("tizen.", "system.", "sdl", "libglfw", "libegl", "libgles")), name
        assert ".so" not in PurePosixPath(leaf).suffixes and not name.startswith("lib/"), name
        assert tpk.open(name).read(4) != b"\x7fELF", name

    manifest = ElementTree.fromstring(tpk.read("tizen-manifest.xml"))
    ns = "{http://tizen.org/ns/packages}"
    assert manifest.get("api-version") == "10.0" and manifest.find(f"{ns}profile").get("name") == "tv"
    assert manifest.find(f"{ns}ui-application").get("exec") == "Hello.Tizen.dll"
    app = manifest.find(f"{ns}ui-application")
    assert manifest.get("package") == app.get("appid") == game.findtext("PropertyGroup/ApplicationId")
    assert manifest.get("version") == shared.findtext("PropertyGroup/ApplicationDisplayVersion")
    assert app.findtext(f"{ns}label") == game.findtext("PropertyGroup/ApplicationTitle")
    assert app.findtext(f"{ns}icon") == "app_icon.png"
    assert tpk.read("shared/res/app_icon.png").startswith(b"\x89PNG\r\n\x1a\n")
    runtime = json.loads(tpk.read("bin/Hello.Tizen.runtimeconfig.json"))["runtimeOptions"]
    assert runtime["tfm"] == "net8.0"
    assert runtime["framework"] == {"name": "Microsoft.NETCore.App", "version": "8.0.0"}
    for binary in ("Hello.Tizen", "Hello.Client", "WindEngine", "WindEngine.Graphics.OpenGL", "WindEngine.Platforms.Tizen"):
        assert f"bin/{binary}.dll" in names, binary
    assets = list((root / "assets" / "compiled").glob("*.catalog")) + list((root / "assets" / "compiled").glob("*.bundle"))
    assert assets and "res/wind-assets/engine.catalog" in names
    for asset in assets:
        entries = [name for name in names if PurePosixPath(name).name == asset.name]
        assert entries == [f"res/wind-assets/{asset.name}"], entries
        assert hashlib.sha256(tpk.read(entries[0])).digest() == hashlib.sha256(asset.read_bytes()).digest(), asset.name
    print(f"PASS Tizen TV 10 / .NET 8 TPK, {len(assets)} assets packaged once; no bundled native or system DLLs")
