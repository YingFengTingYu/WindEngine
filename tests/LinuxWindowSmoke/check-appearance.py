"""Read native X11 window properties and the real XFixes cursor pixels."""
from pathlib import Path
import ctypes as c
from importlib.machinery import SourceFileLoader
from importlib.util import module_from_spec, spec_from_loader
import os
import subprocess
import sys
import tempfile
import time

spec = spec_from_loader("check_x11", SourceFileLoader("check_x11", str(Path(__file__).with_name("check-x11.py"))))
x = module_from_spec(spec)
spec.loader.exec_module(x)
p, u, i = x.p, x.u, x.i
get = x.func(x.x, "XGetWindowProperty", i, p, u, u, c.c_long, c.c_long, i, u,
    c.POINTER(u), c.POINTER(i), c.POINTER(u), c.POINTER(u), c.POINTER(p))

class CursorImage(c.Structure):
    _fields_ = [("x", c.c_short), ("y", c.c_short)] + [
        (name, c.c_ushort) for name in ("width", "height", "hot_x", "hot_y")] + [
        ("serial", u), ("pixels", c.POINTER(u))]

get_cursor = x.func(c.CDLL("libXfixes.so.3"), "XFixesGetCursorImage", c.POINTER(CursorImage), p)

def run(command):
    d = x.op(None)
    assert d
    try:
        with tempfile.TemporaryDirectory() as folder:
            log = Path(folder, "appearance.log")
            env = dict(os.environ, XDG_DATA_HOME=folder, XDG_CACHE_HOME=folder, PULSE_SERVER="tcp:127.0.0.1:1")
            with log.open("wb") as output, subprocess.Popen(command + ["--appearance-smoke"], stdout=output, stderr=output, env=env) as proc:
                def wait(test):
                    for _ in range(200):
                        value = test()
                        if value: return value
                        if proc.poll() is not None: break
                        time.sleep(.02)
                    raise AssertionError(log.read_text(errors="replace") or "timed out")
                def cursor():
                    value = get_cursor(d)
                    assert value
                    try:
                        a = value.contents
                        return (a.width, a.height, a.hot_x, a.hot_y, tuple(pixel & 0xffffffff for pixel in a.pixels[:a.width * a.height]))
                    finally: x.free(c.cast(value, p))
                def tap(keysym):
                    code = x.keysym(d, keysym)
                    assert x.key(d, code, 1, 0) and x.key(d, code, 0, 0)
                    x.sync(d, 0)
                def property(win, atom):
                    kind, fmt, n, extra, data = u(), i(), u(), u(), p()
                    result = get(d, win, x.atom(d, atom, 0), 0, 1024, 0, 0, c.byref(kind), c.byref(fmt),
                                 c.byref(n), c.byref(extra), c.byref(data))
                    assert result == 0 and not extra.value and data
                    try:
                        return kind.value, fmt.value, c.string_at(data, n.value) if fmt.value == 8 else [value & 0xffffffff for value in c.cast(data, c.POINTER(u))[:n.value]]
                    finally: x.free(data)
                try:
                    title = "WindEngine 窗口".encode()
                    win = wait(lambda: x.find(d, title))
                    x.focus(d, win, 1, 0)
                    assert x.move(d, 0, 40, 45, 0)
                    x.sync(d, 0)
                    wait(lambda: x.read_rgb(d, win) == 0x1A485E)
                    assert property(win, b"_NET_WM_NAME") == (x.atom(d, b"UTF8_STRING", 0), 8, title)
                    expected = [2, 2, 0xffff0000, 0x8000ff00, 0xff0000ff, 0x00ffffff]
                    assert property(win, b"_NET_WM_ICON") == (6, 32, expected), property(win, b"_NET_WM_ICON")
                    arrow = cursor()
                    tap(0xffbe)
                    hand = wait(lambda: shape if (shape := cursor()) != arrow else None)
                    tap(0xffbf)
                    beam = wait(lambda: shape if (shape := cursor()) != hand else None)
                    assert beam != arrow
                    tap(0xffc0)
                    custom = (2, 2, 1, 0, (0xffff0000, 0x80008000, 0xff0000ff, 0))
                    wait(lambda: cursor() == custom)
                    tap(0xffc1)
                    wait(lambda: cursor() == hand)
                    msg = (c.c_long * 24)()
                    e = x.Client.from_buffer(msg)
                    e.type, e.display, e.window, e.format = 33, d, win, 32
                    e.message = x.atom(d, b"WM_PROTOCOLS", 0)
                    e.payload[0] = x.atom(d, b"WM_DELETE_WINDOW", 0)
                    assert x.send(d, win, 0, 0, c.byref(msg))
                    x.sync(d, 0)
                    assert proc.wait(timeout=5) == 0
                    print("PASS: UTF-8 title; exact ARGB icon; distinct native cursors; custom hotspot/alpha; invalid image fallback.")
                finally:
                    if proc.poll() is None: proc.kill()
    finally:
        x.close_display(d)

if __name__ == "__main__":
    run(sys.argv[1:])
