"""Run with a real EWMH-compliant WM on an isolated 1280x900 X11 display."""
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

get = x.func(x.x, "XGetWindowProperty", x.i, x.p, x.u, x.u, c.c_long, c.c_long, x.i, x.u,
             c.POINTER(x.u), c.POINTER(x.i), c.POINTER(x.u), c.POINTER(x.u), c.POINTER(x.p))

def run(command):
    d = x.op(None)
    assert d
    try:
        root = x.root(d)
        window_list = x.atom(d, b"_NET_CLIENT_LIST", 0)
        fullscreen_atom = x.atom(d, b"_NET_WM_STATE_FULLSCREEN", 0)
        state_atom = x.atom(d, b"_NET_WM_STATE", 0)
        def property32(window, atom):
            typ, fmt, count, after, data = x.u(), x.i(), x.u(), x.u(), x.p()
            result = get(d, window, atom, 0, 4096, 0, 0, c.byref(typ), c.byref(fmt), c.byref(count),
                         c.byref(after), c.byref(data))
            try:
                if result == 0 and fmt.value == 32 and data:
                    return [n & 0xffffffff for n in c.cast(data, c.POINTER(x.u))[:count.value]]
                return []
            finally:
                if data: x.free(data)

        with tempfile.TemporaryDirectory() as folder:
            log = Path(folder, "fullscreen.log")
            env = dict(os.environ, XDG_DATA_HOME=folder, XDG_CACHE_HOME=folder, PULSE_SERVER="tcp:127.0.0.1:1")
            with log.open("wb") as output, subprocess.Popen(command + ["--fullscreen-smoke"], stdout=output, stderr=output, env=env) as proc:
                def wait(test):
                    for _ in range(300):
                        value = test()
                        if value: return value
                        if proc.poll() is not None: break
                        time.sleep(.02)
                    raise AssertionError(log.read_text(errors="replace") or "timed out")

                def window():
                    for candidate in property32(root, window_list):
                        title = c.c_char_p()
                        if not x.name(d, candidate, c.byref(title)): continue
                        try:
                            if title.value == b"WindEngine Native Linux Smoke": return candidate
                        finally:
                            if title: x.free(title)

                def tap():
                    code = x.keysym(d, 0xffc8) # F11
                    assert x.key(d, code, 1, 0) and x.key(d, code, 0, 0)
                    x.sync(d, 0)

                def size():
                    attrs = x.WindowAttributes()
                    assert x.attributes(d, win, c.byref(attrs))
                    return attrs.width, attrs.height

                try:
                    win = wait(window)
                    def fullscreen(): return fullscreen_atom in property32(win, state_atom)
                    # Do not toggle until both native state and the game drawable agree.
                    def reported(dimensions):
                        line = "size:" + dimensions
                        return log.read_text(errors="replace").splitlines().count(line)

                    wait(lambda: fullscreen() and size() == (1280, 900) and reported("1280x900"))
                    x.focus(d, win, 1, 0)
                    x.sync(d, 0)
                    tap()
                    wait(lambda: not fullscreen() and size() == (320, 200) and reported("320x200") >= 2)
                    tap()
                    wait(lambda: fullscreen() and size() == (1280, 900) and reported("1280x900") >= 2)

                    msg = (c.c_long * 24)()
                    e = x.Client.from_buffer(msg)
                    e.type, e.display, e.window, e.format = 33, d, win, 32
                    e.message = x.atom(d, b"WM_PROTOCOLS", 0)
                    e.payload[0] = x.atom(d, b"WM_DELETE_WINDOW", 0)
                    assert x.send(d, win, 0, 0, c.byref(msg))
                    x.sync(d, 0)
                    assert proc.wait(timeout=5) == 0
                    print("PASS: EWMH start fullscreen; F11 restores 320x200, then switches back to 1280x900.")
                finally:
                    if proc.poll() is None: proc.kill()
    finally:
        x.close_display(d)

if __name__ == "__main__":
    run(sys.argv[1:])
