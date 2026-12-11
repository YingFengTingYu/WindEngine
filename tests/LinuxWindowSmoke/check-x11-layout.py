"""Switch a private X11 server's native multi-group XKB map and keypad lock during a live app."""
import ctypes as c
import pathlib
import runpy
import os
import subprocess
import sys
import tempfile
import time

globals().update({k:v for k,v in runpy.run_path(str(pathlib.Path(__file__).with_name("check-x11.py"))).items()
                  if k in ("x", "func", "p", "i", "u", "op", "find", "focus", "key", "keysym", "sync", "close_display")})
lock_group = func(x, "XkbLockGroup", i, p, c.c_uint, c.c_uint)
lock_mods = func(x, "XkbLockModifiers", i, p, c.c_uint, c.c_uint, c.c_uint)
to_modifiers = func(x, "XkbKeysymToModifiers", c.c_uint, p, u)
d = op(None)
assert d
subprocess.run(["setxkbmap", "-layout", "us,de"], check=True, timeout=5)
with tempfile.TemporaryDirectory() as profile:
    path = pathlib.Path(profile, "app.log")
    with path.open("wb") as log, subprocess.Popen([*sys.argv[1:], "--x11-layout"], stdout=log, stderr=log,
                                                 env=dict(os.environ, XDG_DATA_HOME=profile)) as app:
        def wait(fn):
            for _ in range(160):
                value = fn()
                if value: return value
                if app.poll() is not None: break
                time.sleep(.03)
            raise RuntimeError(path.read_text(errors="replace"))
        def expect(code, symbol, typed=None):
            assert key(d, code, 1, 0)
            sync(d, 0)
            wait(lambda: f"logical:{symbol}\n" in path.read_text(errors="replace"))
            if typed:
                wait(lambda: f"commit:{typed}\n" in path.read_text(errors="replace"))
            assert key(d, code, 0, 0)
            sync(d, 0)
        try:
            w = wait(lambda: find(d))
            focus(d, w, 1, 0)
            sync(d, 0)
            physical_y = keysym(d, ord("y"))
            expect(physical_y, ord("Y"), "y")
            assert lock_group(d, 0x100, 1)
            sync(d, 0)
            expect(physical_y, ord("Z"), "z")
            numeric = keysym(d, 0xffb1)
            mask = to_modifiers(d, 0xff7f)
            assert mask and lock_mods(d, 0x100, mask, 0)
            sync(d, 0)
            expect(numeric, 35)
            assert lock_mods(d, 0x100, mask, mask)
            sync(d, 0)
            expect(numeric, 97, "1")
            print("PASS: X11 live US/German layout and Num Lock affect logical key and typed text.")
        finally:
            if app.poll() is None: app.terminate()
            close_display(d)
