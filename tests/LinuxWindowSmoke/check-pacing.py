"""Test foreground/inactive presentation caps against a real X11 server."""
from pathlib import Path
import ctypes as c
from importlib.machinery import SourceFileLoader
from importlib.util import module_from_spec, spec_from_loader
import os
import statistics
import subprocess
import sys
import tempfile
import time

spec = spec_from_loader("check_x11", SourceFileLoader("check_x11", str(Path(__file__).with_name("check-x11.py"))))
x = module_from_spec(spec)
spec.loader.exec_module(x)

def run(command):
    d = x.op(None)
    assert d, "Use an isolated Xvfb display."
    unmap = x.func(x.x, "XUnmapWindow", x.i, x.p, x.u)
    remap = x.func(x.x, "XMapWindow", x.i, x.p, x.u)
    try:
        with tempfile.TemporaryDirectory() as folder:
            log = Path(folder, "pacing.log")
            env = dict(os.environ, XDG_DATA_HOME=folder, XDG_CACHE_HOME=folder, PULSE_SERVER="tcp:127.0.0.1:1")
            with log.open("wb") as output, subprocess.Popen(command + ["--pacing-smoke"], stdout=output, stderr=output, env=env) as proc:
                def lines():
                    return log.read_text(errors="replace").splitlines()

                def wait(test):
                    for _ in range(320):
                        result = test()
                        if result: return result
                        if proc.poll() is not None: break
                        time.sleep(.02)
                    raise AssertionError("\n".join(lines()))

                def times(focused):
                    prefix = f"frame:{focused}:"
                    return [int(line[len(prefix):]) for line in lines() if line.startswith(prefix) and line[len(prefix):].isdigit()]

                def median_interval(values):
                    return statistics.median(b - a for a, b in zip(values, values[1:]))

                def wakes():
                    return sum(line.startswith("wake:") for line in lines())

                try:
                    win = wait(lambda: x.find(d))
                    x.focus(d, win, 1, 0)
                    x.sync(d, 0)
                    active = wait(lambda: values if len(values := times(1)) >= 14 else None)
                    ms_active = median_interval(active)
                    assert 34 <= ms_active <= 56, (ms_active, active)
                    assert wakes() > 3, "test did not generate enough cross-thread wakes"

                    initial = len(times(0))
                    x.focus(d, x.root(d), 1, 0)
                    x.sync(d, 0)
                    inactive = wait(lambda: values[initial:] if len(values := times(0)) >= initial + 7 else None)
                    ms_inactive = median_interval(inactive)
                    assert 118 <= ms_inactive <= 180, (ms_inactive, inactive)

                    unmap(d, win)
                    x.sync(d, 0)
                    time.sleep(.15)
                    count, work = len(times(0)) + len(times(1)), wakes()
                    time.sleep(.5)
                    assert len(times(0)) + len(times(1)) == count, "presented while unmapped"
                    assert wakes() > work, "stopped processing tasks while unmapped"

                    before = len(times(1))
                    remap(d, win)
                    x.sync(d, 0)
                    x.focus(d, win, 1, 0)
                    x.sync(d, 0)
                    wait(lambda: len(times(1)) >= before + 4)

                    msg = (c.c_long * 24)()
                    e = x.Client.from_buffer(msg)
                    e.type, e.display, e.window, e.format = 33, d, win, 32
                    e.message = x.atom(d, b"WM_PROTOCOLS", 0)
                    e.payload[0] = x.atom(d, b"WM_DELETE_WINDOW", 0)
                    assert x.send(d, win, 0, 0, c.byref(msg))
                    x.sync(d, 0)
                    assert proc.wait(timeout=5) == 0, lines()
                    print(f"PASS: nominal 24/7 FPS, median intervals {ms_active} and {ms_inactive} ms; wakes do not overspeed; unmap pauses drawing without blocking tasks; remap resumes.")
                finally:
                    if proc.poll() is None: proc.kill()
    finally:
        x.close_display(d)

if __name__ == "__main__":
    run(sys.argv[1:])
