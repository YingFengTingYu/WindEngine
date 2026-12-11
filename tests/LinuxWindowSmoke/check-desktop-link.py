"""Exercise GIO against an isolated XDG handler; never open a real browser."""
import os
import pathlib
import subprocess
import sys
import tempfile
import time

with tempfile.TemporaryDirectory(prefix="windengine-desktop-") as temporary:
    root = pathlib.Path(temporary)
    applications = root / "share" / "applications"
    applications.mkdir(parents=True)
    config = root / "config"
    config.mkdir()
    recorder = root / "record-uri"
    recorder.write_text('#!/bin/sh\nprintf "%s\\n" "$@" > "$WIND_CAPTURE_URI"\n')
    recorder.chmod(0o700)
    (applications / "wind-browser-fixture.desktop").write_text(
        "[Desktop Entry]\nType=Application\nName=Wind fixture\n"
        f"Exec={recorder} %u\nMimeType=x-scheme-handler/https;\n"
        "Terminal=false\nDBusActivatable=false\n"
    )
    (config / "mimeapps.list").write_text(
        "[Default Applications]\nx-scheme-handler/https=wind-browser-fixture.desktop;\n"
    )
    empty = root / "empty"
    empty.mkdir()
    result = root / "uri.log"
    context = dict(os.environ, XDG_DATA_HOME=str(root / "share"), XDG_DATA_DIRS=str(empty),
                   XDG_CONFIG_HOME=str(config), XDG_CONFIG_DIRS=str(empty),
                   XDG_CURRENT_DESKTOP="WindFixture", WIND_CAPTURE_URI=str(result))
    for key in ("DISPLAY", "WAYLAND_DISPLAY", "DBUS_SESSION_BUS_ADDRESS", "GIO_USE_PORTALS", "BROWSER"):
        context.pop(key, None)
    url = "https://example.invalid/wind?literal=%3B%24%28not-a-command%29&b=1"
    subprocess.run([*sys.argv[1:], "--desktop-link", url], env=context, check=True, timeout=10)
    for _ in range(100):
        if result.is_file() and result.read_text():
            break
        time.sleep(0.02)
    assert result.read_text().splitlines() == [url]
    print("PASS: GIO dispatched exactly one HTTP(S) URL argument to the isolated XDG handler")
