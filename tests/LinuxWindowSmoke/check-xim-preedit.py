"""Drive a real XIM context using a separate protocol server on isolated Xvfb."""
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

def run(fixture, mode, command):
    d = x.op(None)
    if not d: raise RuntimeError("Use an isolated Xvfb display.")
    try:
        with tempfile.TemporaryDirectory() as folder:
            engine = Path(folder, "engine.log")
            server = Path(folder, "server.log")
            env = dict(os.environ, LC_ALL="C.UTF-8", XMODIFIERS="@im=windengine_fixture",
                       XDG_DATA_HOME=folder, XDG_CACHE_HOME=folder)
            def logs():
                return (engine.read_text(errors="replace").splitlines() if engine.exists() else [],
                        server.read_text(errors="replace").splitlines())
            def wait(test):
                for _ in range(320):
                    value = test()
                    if value: return value
                    time.sleep(.02)
                raise AssertionError(logs())
            def tap(symbol):
                code = x.keysym(d, symbol)
                assert code and x.key(d, code, 1, 0) and x.key(d, code, 0, 0)
                x.sync(d, 0)
            with server.open("wb") as output, subprocess.Popen([fixture, mode], stdout=output, stderr=output, env=env) as im:
                try:
                    wait(lambda: "ready" in logs()[1])
                    with engine.open("wb") as eo, subprocess.Popen(command + ["--text-smoke"], stdout=eo, stderr=eo, env=env) as proc:
                        try:
                            win = wait(lambda: x.find(d))
                            x.focus(d, win, 1, 0)
                            x.sync(d, 0)
                            wait(lambda: "editor-ready" in logs()[0] and x.read_rgb(d, win) == 0x1A485E)
                            if mode == "callbacks":
                                wait(lambda: "style:402" in logs()[1])
                                tap(ord("q"))
                                wait(lambda: "preedit:3:水🌱" in logs()[0])
                                tap(ord("w"))
                                wait(lambda: "preedit:2:水界" in logs()[0])
                                tap(ord("e"))
                                wait(lambda: "preedit:1:水界" in logs()[0])
                                tap(ord("r"))
                                wait(lambda: "text:水界" in logs()[0])
                                assert [line for line in logs()[0] if line.startswith("text:")] == ["text:水界"], logs()
                                tap(ord("q"))
                                wait(lambda: logs()[0].count("preedit:3:水🌱") == 2)
                                losses = logs()[0].count("focus-out")
                                x.focus(d, x.root(d), 1, 0)
                                x.sync(d, 0)
                                wait(lambda: logs()[0].count("focus-out") > losses)
                                wait(lambda: logs()[0].count("preedit:0:") == 2)
                                print("PASS: external XIM start, UTF-16 caret, partial replacement, caret callback, commit and blur")
                            else:
                                wait(lambda: "style:404" in logs()[1])
                                def spots():
                                    return [tuple(map(int,line.split(":")[1:])) for line in logs()[1] if line.startswith("spot:")]
                                before = wait(lambda: spots() if len(spots()) >= 2 else None)[-1]
                                tap(ord("m"))
                                tap(ord("m"))
                                wait(lambda: "text:mm" in logs()[0])
                                after = wait(lambda: spots() if spots()[-1][0] > before[0] else None)[-1]
                                assert before[1] == after[1] and before[1] > 0, (before, after)
                                print(f"PASS: external XIM received the moving caret {before} -> {after}")
                            msg = (c.c_long * 24)()
                            e = x.Client.from_buffer(msg)
                            e.type, e.display, e.window, e.format = 33, d, win, 32
                            e.message = x.atom(d, b"WM_PROTOCOLS", 0)
                            e.payload[0] = x.atom(d, b"WM_DELETE_WINDOW", 0)
                            assert x.send(d, win, 0, 0, c.byref(msg))
                            x.sync(d, 0)
                            assert proc.wait(timeout=5) == 0, logs()
                        finally:
                            if proc.poll() is None: proc.kill()
                finally:
                    if im.poll() is None: im.terminate()
    finally:
        x.close_display(d)

if __name__ == "__main__":
    run(sys.argv[1], sys.argv[2], sys.argv[3:])
