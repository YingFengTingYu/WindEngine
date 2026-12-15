"""Test named output startup via EWMH with two active Xorg dummy RandR outputs."""
import ctypes as c
import os
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from runpy import run_path

base = run_path(str(Path(__file__).with_name("check-fullscreen.py")))
x, get = base["x"], base["get"]
translate = x.func(x.x, "XTranslateCoordinates", x.i, x.p, x.u, x.u, x.i, x.i,
                   c.POINTER(x.i), c.POINTER(x.i), c.POINTER(x.u))
warp = x.func(x.x, "XWarpPointer", x.i, x.p, x.u, x.u, x.i, x.i, c.c_uint, c.c_uint, x.i, x.i)

display = x.op(None)
assert display, "Use a private Xorg dummy display and an EWMH window manager."
try:
    root = x.root(display)
    clients = x.atom(display, b"_NET_CLIENT_LIST", 0)

    def find_window():
        typ, fmt, count, after, data = x.u(), x.i(), x.u(), x.u(), x.p()
        try:
            if get(display, root, clients, 0, 4096, 0, 0, c.byref(typ), c.byref(fmt),
                   c.byref(count), c.byref(after), c.byref(data)) or fmt.value != 32 or not data:
                return None
            for window in c.cast(data, c.POINTER(x.u))[:count.value]:
                title = c.c_char_p()
                if not x.name(display, window, c.byref(title)):
                    continue
                try:
                    if title.value == b"WindEngine Native Linux Smoke":
                        return window
                finally:
                    if title:
                        x.free(title)
        finally:
            if data:
                x.free(data)

    for output, expected_x in (("DUMMY1", 800), ("unplugged-output", 0)):
        warp(display, 0, root, 0, 0, 0, 0, 20, 20)
        x.sync(display, 0)
        with tempfile.TemporaryDirectory() as storage:
            log = Path(storage, "log")
            env = dict(os.environ, XDG_DATA_HOME=storage, XDG_CACHE_HOME=storage, PULSE_SERVER="tcp:127.0.0.1:1")
            with log.open("wb") as stream, subprocess.Popen(
                [*sys.argv[1:], "--x11-displays", output], stdout=stream, stderr=stream, env=env
            ) as child:
                try:
                    observed = None
                    for _ in range(250):
                        window = find_window()
                        if window:
                            rx, ry, unused = x.i(), x.i(), x.u()
                            attrs = x.WindowAttributes()
                            if (x.attributes(display, window, c.byref(attrs)) and
                                    translate(display, window, root, 0, 0, c.byref(rx), c.byref(ry), c.byref(unused))):
                                observed = (rx.value, ry.value, attrs.width, attrs.height)
                                if observed == (expected_x, 0, 800, 600):
                                    break
                        if child.poll() is not None:
                            break
                        time.sleep(.02)
                    else:
                        raise AssertionError(f"Wrong fullscreen placement for {output}: {observed}\n{log.read_text(errors='replace')}")
                    assert child.poll() is None and window, log.read_text(errors="replace")
                    msg = (c.c_long * 24)()
                    event = x.Client.from_buffer(msg)
                    event.type, event.display, event.window, event.format = 33, display, window, 32
                    event.message = x.atom(display, b"WM_PROTOCOLS", 0)
                    event.payload[0] = x.atom(display, b"WM_DELETE_WINDOW", 0)
                    assert x.send(display, window, 0, 0, c.byref(msg))
                    x.sync(display, 0)
                    assert child.wait(timeout=5) == 0, log.read_text(errors="replace")
                    assert "PASS client: two RandR outputs" in log.read_text(errors="replace")
                    print(f"PASS X11: {output} fullscreen on x={expected_x}, 800x600")
                finally:
                    if child.poll() is None:
                        child.kill()
finally:
    x.close_display(display)
