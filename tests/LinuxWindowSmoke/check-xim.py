"""Exercise real X11 key events, local XIM Compose, and WindEngine's own editor."""
from pathlib import Path
import ctypes as c
import os
import subprocess
import sys
import tempfile
import time

from importlib.machinery import SourceFileLoader
from importlib.util import module_from_spec, spec_from_loader

spec = spec_from_loader("check_x11", SourceFileLoader("check_x11", str(Path(__file__).with_name("check-x11.py"))))
x = module_from_spec(spec)
spec.loader.exec_module(x)

def run(command):
    d = x.op(None)
    if not d:
        raise RuntimeError("Use an isolated Xvfb display with XTEST.")
    try:
        map_key = x.func(x.x, "XChangeKeyboardMapping", x.i, x.p, x.i, x.i, c.POINTER(x.u), x.i)
        # Give the isolated X server a Compose key and a direct Unicode layout key.
        table = (x.u * 2)(0xff20, 0x01006C34)
        map_key(d, 200, 1, table, 2)
        x.sync(d, 0)
        with tempfile.TemporaryDirectory() as folder:
            log = Path(folder, "text.log")
            env = dict(os.environ, XDG_DATA_HOME=folder, XDG_CACHE_HOME=folder, LC_ALL="C.UTF-8", XMODIFIERS="@im=none")
            with log.open("wb") as output, subprocess.Popen(command + ["--text-smoke"], stdout=output, stderr=output, env=env) as proc:
                def lines():
                    return log.read_text(encoding="utf-8", errors="replace").splitlines()

                def wait(fn):
                    for _ in range(240):
                        got = fn()
                        if got: return got
                        if proc.poll() is not None: break
                        time.sleep(.025)
                    raise RuntimeError("\n".join(lines()))

                def tap(code):
                    assert x.key(d, code, 1, 0) and x.key(d, code, 0, 0)
                    x.sync(d, 0)

                def symbol(keysym):
                    code = x.keysym(d, keysym)
                    assert code
                    tap(code)

                try:
                    win = wait(lambda: x.find(d))
                    x.focus(d, win, 1, 0)
                    x.sync(d, 0)
                    wait(lambda: "editor-ready" in lines())
                    # Allow the host to process X11 FocusIn before typing.
                    wait(lambda: x.read_rgb(d, win) == 0x1A485E)
                    symbol(ord("a"))
                    wait(lambda: "text:a" in lines())
                    tap(201)                        # 水
                    wait(lambda: "text:a水" in lines())
                    tap(200)                        # Multi_key
                    symbol(ord("'"))
                    symbol(ord("e"))
                    wait(lambda: "text:a水é" in lines())
                    # Alt+letter is not a printable commit. Backspace still arrives as a key.
                    alt = x.keysym(d, 0xffe9)
                    assert x.key(d, alt, 1, 0)
                    symbol(ord("x"))
                    assert x.key(d, alt, 0, 0)
                    symbol(0xff08)                  # BackSpace
                    wait(lambda: lines().count("text:a水") == 2)
                    assert [line for line in lines() if line.startswith("text:")] == [
                        "text:a", "text:a水", "text:a水é", "text:a水"
                    ], lines()
                    control = x.keysym(d, 0xffe3)
                    assert x.key(d, control, 1, 0)
                    symbol(ord("a"))
                    assert x.key(d, control, 0, 0)
                    symbol(ord("b"))
                    wait(lambda: "text:b" in lines())
                    # A Compose prefix belongs only to the current focus session.
                    tap(200)
                    symbol(ord("'"))
                    losses = lines().count("focus-out")
                    gains = lines().count("focus-in")
                    x.focus(d, x.root(d), 1, 0)
                    x.sync(d, 0)
                    wait(lambda: lines().count("focus-out") > losses)
                    x.focus(d, win, 1, 0)
                    x.sync(d, 0)
                    wait(lambda: lines().count("focus-in") > gains)
                    symbol(ord("e"))
                    wait(lambda: "text:be" in lines())
                    msg = (c.c_long * 24)()
                    e = x.Client.from_buffer(msg)
                    e.type, e.display, e.window, e.format = 33, d, win, 32
                    e.message = x.atom(d, b"WM_PROTOCOLS", 0)
                    e.payload[0] = x.atom(d, b"WM_DELETE_WINDOW", 0)
                    assert x.send(d, win, 0, 0, c.byref(msg))
                    x.sync(d, 0)
                    assert proc.wait(timeout=5) == 0, lines()
                    print("PASS: X11 keyboard, Unicode 水, local XIM Compose é, shortcuts, backspace and Compose reset on blur in a WindEngine editor")
                finally:
                    if proc.poll() is None: proc.kill()
    finally:
        x.close_display(d)


if __name__ == "__main__":
    run(sys.argv[1:])
