"""Move a real X11 window across two RandR logical monitors on isolated Xvfb."""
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

def run(command):
    # Keep this X connection open during xrandr invocations so the X server does
    # not reset tests' monitor definitions when xrandr disconnects.
    d = x.op(None)
    assert d, "Use an isolated 1280x900 Xvfb display."
    move = x.func(x.x, "XMoveWindow", x.i, x.p, x.u, x.i, x.i)
    try:
        def randr(*args):
            return subprocess.check_output(["xrandr", *args], text=True)

        outputs = randr("--query")
        output = next(line.split()[0] for line in outputs.splitlines() if " connected" in line)
        randr("--setmonitor", "WindTestLeft", "600/160x900/240+0+0", "none")
        randr("--setmonitor", "WindTestRight", "680/180x900/240+600+0", output)
        definitions = randr("--listactivemonitors")
        assert "WindTestLeft" in definitions and "WindTestRight" in definitions, definitions
        with tempfile.TemporaryDirectory() as folder:
            log = Path(folder, "monitors.log")
            env = dict(os.environ, XDG_DATA_HOME=folder, XDG_CACHE_HOME=folder, PULSE_SERVER="tcp:127.0.0.1:1")
            with log.open("wb") as stream, subprocess.Popen(command + ["--monitor-smoke"], stdout=stream, stderr=stream, env=env) as proc:
                def lines():
                    return log.read_text(errors="replace").splitlines()

                def wait(test):
                    for _ in range(260):
                        result = test()
                        if result: return result
                        if proc.poll() is not None: break
                        time.sleep(.02)
                    raise AssertionError("\n".join(lines()) or "timed out")

                try:
                    win = wait(lambda: x.find(d))
                    x.focus(d, win, 1, 0)
                    x.sync(d, 0)
                    wait(lambda: "monitor:600x900" in lines())
                    # Top-left is still on the left, but most of the window now
                    # overlaps the right monitor.
                    move(d, win, 550, 40)
                    x.sync(d, 0)
                    wait(lambda: "monitor:680x900" in lines())
                    move(d, win, 400, 40)
                    x.sync(d, 0)
                    wait(lambda: lines().count("monitor:600x900") == 2)
                    randr("--delmonitor", "WindTestLeft")
                    randr("--delmonitor", "WindTestRight")
                    wait(lambda: "monitor:1280x900" in lines())
                    msg = (c.c_long * 24)()
                    e = x.Client.from_buffer(msg)
                    e.type, e.display, e.window, e.format = 33, d, win, 32
                    e.message = x.atom(d, b"WM_PROTOCOLS", 0)
                    e.payload[0] = x.atom(d, b"WM_DELETE_WINDOW", 0)
                    assert x.send(d, win, 0, 0, c.byref(msg))
                    x.sync(d, 0)
                    assert proc.wait(timeout=5) == 0, lines()
                    print("PASS: display dimensions follow largest overlap (600→680→600 pixels); switching back to one monitor reports 1280.")
                finally:
                    if proc.poll() is None: proc.kill()
    finally:
        x.close_display(d)

if __name__ == "__main__":
    run(sys.argv[1:])
