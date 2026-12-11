"""Run against the caller's isolated X11 display, or --headless for stderr fallback."""
import os
import re
import subprocess
import sys
import time

if sys.argv[1] == "--headless":
    result = subprocess.run([*sys.argv[2:], "--gtk-error-smoke"], env={**os.environ, "DISPLAY": "", "WAYLAND_DISPLAY": ""},
                            text=True, capture_output=True, timeout=7, check=True)
    assert "dismissed" in result.stdout and "WindEngine 错误测试" in result.stderr
    print("PASS: headless error reports to stderr.")
else:
    import runpy
    from pathlib import Path
    globals().update({key:value for key,value in runpy.run_path(str(Path(__file__).with_name("check-x11.py"))).items()
                      if key in ("op", "find", "focus", "keysym", "key", "sync", "close_display")})
    display = op(None)
    assert display
    with subprocess.Popen([*sys.argv[1:], "--gtk-error-smoke"], env={**os.environ, "GDK_BACKEND": "x11"},
                          text=True, stdout=subprocess.PIPE) as app:
        try:
            until = time.monotonic() + 8
            window = None
            while not window and app.poll() is None and time.monotonic() < until:
                listing = subprocess.check_output(["xwininfo", "-root", "-tree"], text=True, timeout=2)
                match = re.search(r'^\s*(0x[0-9a-f]+) "WindEngine 错误测试":', listing, re.MULTILINE)
                if match: window = int(match.group(1), 16)
                time.sleep(.05)
            assert window, "native GTK alert was not displayed"
            focus(display, window, 1, 0)
            esc = keysym(display, 0xff1b)
            assert key(display, esc, 1, 0) and key(display, esc, 0, 0)
            sync(display, 0)
            assert app.wait(timeout=5) == 0 and "dismissed" in app.stdout.read()
            print("PASS: native GTK error window, Unicode title and Escape dismissal.")
        finally:
            if app.poll() is None:
                app.kill()
            close_display(display)
