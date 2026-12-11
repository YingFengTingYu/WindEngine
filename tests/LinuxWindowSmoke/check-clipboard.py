"""End-to-end CLIPBOARD test with a separate X11 client on isolated Xvfb."""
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

def native(name, result, *args):
    return x.func(x.x, name, result, *args)

create = native("XCreateSimpleWindow", u, p, u, i, i, c.c_uint, c.c_uint, c.c_uint, u, u)
destroy = native("XDestroyWindow", i, p, u)
select = native("XSelectInput", i, p, u, c.c_long)
next_event = native("XNextEvent", i, p, p)
pending = native("XPending", i, p)
get_owner = native("XGetSelectionOwner", u, p, u)
set_owner = native("XSetSelectionOwner", i, p, u, u, u)
convert = native("XConvertSelection", i, p, u, u, u, u, u)
change = native("XChangeProperty", i, p, u, u, u, i, i, p, i)
get = native("XGetWindowProperty", i, p, u, u, c.c_long, c.c_long, i, u, c.POINTER(u), c.POINTER(i),
             c.POINTER(u), c.POINTER(u), c.POINTER(p))

class Header(c.Structure):
    _fields_ = [("type", i), ("serial", u), ("send", i), ("display", p)]
class Request(c.Structure):
    _fields_ = [("header", Header)] + [(name, u) for name in ("owner","requestor","selection","target","property","time")]
class Notify(c.Structure):
    _fields_ = [("header", Header)] + [(name, u) for name in ("requestor","selection","target","property","time")]
class Property(c.Structure):
    _fields_ = [("header", Header)] + [(name, u) for name in ("window","atom","time")] + [("state", i)]

def run(command):
    d = x.op(None)
    if not d:
        raise RuntimeError("Use an isolated Xvfb display with XTEST.")
    try:
        peer = create(d, x.root(d), 0, 0, 1, 1, 0, 0, 0)
        clipboard, utf8, targets, prop, incr = [
            x.atom(d, name, 0) for name in (b"CLIPBOARD", b"UTF8_STRING", b"TARGETS", b"WIND_TEST_CLIP", b"INCR")]
        with tempfile.TemporaryDirectory() as folder:
            log = Path(folder, "clipboard.log")
            env = dict(os.environ, XDG_DATA_HOME=folder, XDG_CACHE_HOME=folder, LC_ALL="C.UTF-8", XMODIFIERS="@im=none")
            with log.open("wb") as output, subprocess.Popen(command + ["--text-smoke"], stdout=output, stderr=output, env=env) as proc:
                def lines():
                    return log.read_text(encoding="utf-8", errors="replace").splitlines()

                def wait(test, timeout=6):
                    end = time.monotonic() + timeout
                    while proc.poll() is None and time.monotonic() < end:
                        result = test()
                        if result: return result
                        time.sleep(.015)
                    raise RuntimeError("timed out: " + "\n".join(lines()))

                def event(type_, predicate=lambda event: True):
                    while pending(d):
                        buf = (c.c_long * 24)()
                        next_event(d, c.byref(buf))
                        if Header.from_buffer(buf).type == type_ and predicate(buf):
                            return buf
                    return None

                def request(target=None):
                    return Request.from_buffer(wait(lambda: event(30, lambda b:
                        target is None or Request.from_buffer(b).target == target)))

                def notify(r, result):
                    buf = (c.c_long * 24)()
                    n = Notify.from_buffer(buf)
                    n.header.type, n.header.display = 31, d
                    n.requestor, n.selection, n.target, n.property, n.time = (
                        r.requestor, r.selection, r.target, result, r.time)
                    assert x.send(d, r.requestor, 0, 0, c.byref(buf))
                    x.sync(d, 0)

                def set_bytes(r, payload):
                    change(d, r.requestor, r.property, r.target, 8, 0, c.c_char_p(payload), len(payload))

                def request_text(target):
                    convert(d, clipboard, target, prop, peer, 0)
                    x.sync(d, 0)
                    answer = Notify.from_buffer(wait(lambda: event(31)))
                    assert answer.property == prop and answer.target == target
                    kind, fmt, count, extra, data = u(), i(), u(), u(), p()
                    assert get(d, peer, prop, 0, 1024, 1, 0, c.byref(kind), c.byref(fmt), c.byref(count),
                               c.byref(extra), c.byref(data)) == 0 and not extra.value
                    try:
                        return (kind.value, fmt.value, c.string_at(data, count.value) if fmt.value == 8
                                else list(c.cast(data, c.POINTER(u))[:count.value]))
                    finally:
                        if data: x.free(data)

                def key(sym, down):
                    code = x.keysym(d, sym)
                    assert code and x.key(d, code, down, 0)

                def ctrl(letter):
                    key(0xffe3, 1)
                    key(ord(letter), 1)
                    key(ord(letter), 0)
                    key(0xffe3, 0)
                    x.sync(d, 0)

                def own():
                    set_owner(d, clipboard, peer, 0)
                    x.sync(d, 0)
                    assert get_owner(d, clipboard) == peer

                def text(value):
                    wait(lambda: "text:" + value in lines())

                try:
                    win = wait(lambda: x.find(d))
                    x.focus(d, win, 1, 0)
                    x.sync(d, 0)
                    wait(lambda: "editor-ready" in lines() and x.read_rgb(d, win) == 0x1A485E)
                    initial = "摩尔 🌱"
                    own()
                    ctrl("v")
                    r = request(utf8)
                    set_bytes(r, initial.encode())
                    notify(r, r.property)
                    text(initial)
                    ctrl("a")
                    ctrl("c")
                    wait(lambda: get_owner(d, clipboard) == win)
                    assert request_text(targets) == (4, 32, [targets, utf8, 31])
                    assert request_text(utf8) == (utf8, 8, initial.encode())

                    # A disappearing peer must not terminate the game with a BadWindow.
                    abandoned = create(d, x.root(d), 0, 0, 1, 1, 0, 0, 0)
                    convert(d, clipboard, utf8, prop, abandoned, 0)
                    destroy(d, abandoned)
                    x.sync(d, 0)
                    assert request_text(utf8) == (utf8, 8, initial.encode())
                    ctrl("x")
                    text("")
                    assert request_text(utf8) == (utf8, 8, initial.encode())
                    ctrl("v")
                    wait(lambda: lines().count("text:" + initial) == 2)

                    # Refuse UTF8_STRING, then reply with a real ISO-8859-1 STRING.
                    own()
                    ctrl("a")
                    ctrl("v")
                    r = request(utf8)
                    notify(r, 0)
                    r = request(31)
                    set_bytes(r, b"caf\xe9")
                    notify(r, r.property)
                    text("café")

                    # Split a Unicode code point across INCR chunks; decode only once complete.
                    own()
                    ctrl("a")
                    ctrl("v")
                    r = request(utf8)
                    select(d, r.requestor, 1 << 22)
                    value = "长文本🌱".encode()
                    length = u(len(value))
                    change(d, r.requestor, r.property, incr, 32, 0, c.byref(length), 1)
                    notify(r, r.property)
                    for chunk in (value[:1], value[1:4], value[4:], b""):
                        wait(lambda: event(28, lambda b: Property.from_buffer(b).state == 1))
                        set_bytes(r, chunk)
                        x.sync(d, 0)
                    text("长文本🌱")

                    # An owner that never responds must not freeze editing.
                    own()
                    ctrl("a")
                    ctrl("v")
                    request(utf8)
                    key(ord("j"), 1)
                    key(ord("j"), 0)
                    x.sync(d, 0)
                    text("j")
                    time.sleep(1.1)
                    ctrl("a")
                    ctrl("v")
                    r = request(utf8)
                    set_bytes(r, b"retry")
                    notify(r, r.property)
                    text("retry")

                    msg = (c.c_long * 24)()
                    e = x.Client.from_buffer(msg)
                    e.type, e.display, e.window, e.format = 33, d, win, 32
                    e.message = x.atom(d, b"WM_PROTOCOLS", 0)
                    e.payload[0] = x.atom(d, b"WM_DELETE_WINDOW", 0)
                    assert x.send(d, win, 0, 0, c.byref(msg))
                    x.sync(d, 0)
                    assert proc.wait(timeout=5) == 0, lines()
                    print("PASS: UTF-8 in both directions, Ctrl+C/X/V, ownership, disappeared peer, Latin-1 fallback, INCR and timeout/retry.")
                finally:
                    if proc.poll() is None: proc.kill()
    finally:
        x.close_display(d)


if __name__ == "__main__":
    run(sys.argv[1:])
