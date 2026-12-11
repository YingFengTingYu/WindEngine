"""End-to-end test against a caller-provided, isolated X server. Needs XTEST on the test server."""
import ctypes as c
import os
import pathlib
import subprocess
import sys
import tempfile
import time

x = c.CDLL("libX11.so.6")
xt = c.CDLL("libXtst.so.6")
p, u, i = c.c_void_p, c.c_ulong, c.c_int

def func(lib, name, result, *args):
    f = getattr(lib, name)
    f.restype, f.argtypes = result, list(args)
    return f

op = func(x, "XOpenDisplay", p, c.c_char_p)
root = func(x, "XDefaultRootWindow", u, p)
query = func(x, "XQueryTree", i, p, u, c.POINTER(u), c.POINTER(u), c.POINTER(c.POINTER(u)), c.POINTER(c.c_uint))
name = func(x, "XFetchName", i, p, u, c.POINTER(c.c_char_p))
free = func(x, "XFree", i, p)
sync = func(x, "XSync", i, p, i)
focus = func(x, "XSetInputFocus", i, p, u, i, u)
resize = func(x, "XResizeWindow", i, p, u, c.c_uint, c.c_uint)
image = func(x, "XGetImage", p, p, u, i, i, c.c_uint, c.c_uint, u, i)
pixel = func(x, "XGetPixel", u, p, i, i)
destroy = func(x, "XDestroyImage", i, p)
atom = func(x, "XInternAtom", u, p, c.c_char_p, i)
send = func(x, "XSendEvent", i, p, u, i, c.c_long, p)
keysym = func(x, "XKeysymToKeycode", c.c_ubyte, p, u)
key = func(xt, "XTestFakeKeyEvent", i, p, c.c_uint, i, u)
button = func(xt, "XTestFakeButtonEvent", i, p, c.c_uint, i, u)
move = func(xt, "XTestFakeMotionEvent", i, p, i, i, i, u)
close_display = func(x, "XCloseDisplay", i, p)

class WindowAttributes(c.Structure):
    _fields_ = [(n, i) for n in ("x", "y", "width", "height", "border", "depth")] + [
        ("visual", p), ("root", u)] + [(n, i) for n in ("clazz", "gravity", "win_gravity", "backing_store")] + [
        ("planes", u), ("pixel", u), ("save_under", i), ("colormap", u), ("installed", i), ("map_state", i),
        ("all_masks", c.c_long), ("our_mask", c.c_long), ("no_prop", c.c_long), ("override", i), ("screen", p)]

attributes = func(x, "XGetWindowAttributes", i, p, u, c.POINTER(WindowAttributes))

class Client(c.Structure):
    _fields_ = [("type", i), ("serial", u), ("send", i), ("display", p), ("window", u),
                ("message", u), ("format", i), ("payload", c.c_long * 5)]

def read_rgb(d, win):
    img = image(d, win, 8, 8, 1, 1, u(-1), 2)
    if not img:
        raise RuntimeError("XGetImage failed")
    try:
        return pixel(img, 0, 0) & 0xFFFFFF
    finally:
        destroy(img)

def find(d, title_bytes=b"WindEngine Native Linux Smoke"):
    r, par, children, count = u(), u(), c.POINTER(u)(), c.c_uint()
    query(d, root(d), c.byref(r), c.byref(par), c.byref(children), c.byref(count))
    try:
        for j in range(count.value):
            title = c.c_char_p()
            if name(d, children[j], c.byref(title)):
                try:
                    if title.value == title_bytes:
                        attr = WindowAttributes()
                        if attributes(d, children[j], c.byref(attr)) and attr.map_state == 2:
                            return children[j]
                finally:
                    if title: free(title)
    finally:
        if children: free(children)

def run(command):
    d = op(None)
    if not d:
        raise RuntimeError("Use an isolated X11 test display, e.g. Xvfb.")
    try:
        with tempfile.TemporaryDirectory() as folder:
            log = pathlib.Path(folder, "app.log")
            env = dict(os.environ, XDG_DATA_HOME=folder, XDG_CACHE_HOME=folder)
            with log.open("wb") as output, subprocess.Popen(command, stdout=output, stderr=output, env=env) as proc:
                def wait(fn):
                    for _ in range(400):
                        found = fn()
                        if found:
                            return found
                        if proc.poll() is not None:
                            break
                        time.sleep(.025)
                    raise RuntimeError(log.read_text(errors="replace") or "timed out")
                has = lambda s: s in log.read_text(errors="replace")
                try:
                    win = wait(lambda: find(d))
                    # The supplied test X server need not have a window manager.
                    focus(d, win, 1, 0)
                    sync(d, 0)
                    wait(lambda: read_rgb(d, win) == 0x1A485E)
                    if "--gles2-smoke" in command:
                        wait(lambda: has("gles2:verified"))
                    maps = pathlib.Path(f"/proc/{proc.pid}/maps").read_text().lower()
                    assert all(s not in maps for s in ("libsdl", "libglfw")), "unexpected native library"
                    use_vulkan = "--vulkan" in command or "--auto-vulkan" in command
                    library = "libvulkan.so" if use_vulkan else "libgl.so" if "--desktop-gl" in command else "libglesv2.so"
                    assert (use_vulkan or "libegl.so" in maps) and library in maps, "Requested system EGL/OpenGL libraries did not load"
                    resize(d, win, 460, 270)
                    sync(d, 0)
                    wait(lambda: has("size:460x270"))
                    wait(lambda: read_rgb(d, win) == 0x1A485E)
                    code = keysym(d, ord("a"))
                    assert key(d, code, 1, 0)
                    sync(d, 0)
                    wait(lambda: has("key-down"))
                    assert key(d, code, 0, 0)
                    sync(d, 0)
                    wait(lambda: has("key-up"))
                    assert move(d, 0, 43, 67, 0) and button(d, 1, 1, 0)
                    sync(d, 0)
                    wait(lambda: has("mouse"))
                    # Core X11 automatically grabs the pointer for an in-window press.
                    # The host must preserve movement and release beyond the 460x270 bounds.
                    assert move(d, 0, 475, 310, 0)
                    sync(d, 0)
                    wait(lambda: has("outside-drag"))
                    assert button(d, 1, 0, 0)
                    sync(d, 0)
                    wait(lambda: has("outside-release"))
                    assert move(d, 0, 43, 67, 0)
                    assert button(d, 4, 1, 0) and button(d, 4, 0, 0)
                    sync(d, 0)
                    wait(lambda: has("scroll"))
                    msg = (c.c_long * 24)()
                    event = Client.from_buffer(msg)
                    event.type, event.display, event.window, event.format = 33, d, win, 32
                    event.message = atom(d, b"WM_PROTOCOLS", 0)
                    event.payload[0] = atom(d, b"WM_DELETE_WINDOW", 0)
                    assert send(d, win, 0, 0, c.byref(msg))
                    sync(d, 0)
                    assert proc.wait(timeout=5) == 0 and has("closed"), log.read_text(errors="replace")
                    print(f"PASS ({library}): X11 pixels, resize, key down/up, outside drag/release, wheel, WM_DELETE_WINDOW, no SDL/GLFW mapping")
                finally:
                    if proc.poll() is None:
                        proc.kill()
    finally:
        close_display(d)

if __name__ == "__main__":
    run(sys.argv[1:])
