"""Independent X11 peer verifies outgoing INCR, abandoned requests and clipboard-manager handoff."""
import ctypes as c
import os
from pathlib import Path
import runpy
import subprocess
import sys
import tempfile
import time

globals().update({k:v for k,v in runpy.run_path(str(Path(__file__).with_name("check-clipboard.py"))).items()
                  if k in ("x", "p", "u", "i", "create", "destroy", "select", "next_event", "pending",
                           "get_owner", "set_owner", "convert", "get", "Header", "Request", "Notify", "Property")})
d = x.op(None)
assert d
atoms = ("CLIPBOARD", "UTF8_STRING", "INCR", "WIND_TEST_CLIP", "CLIPBOARD_MANAGER", "SAVE_TARGETS")
clipboard, utf8, incr, prop, manager, save_targets = (x.atom(d, a.encode(), 0) for a in atoms)
peer = create(d, x.root(d), 0, 0, 1, 1, 0, 0, 0)
select(d, peer, 1 << 22)
expected = ("庄🌱z" * 20000).encode()
assert len(expected) == 160000

def wait(f, seconds=5):
    until = time.monotonic() + seconds
    while time.monotonic() < until:
        value = f()
        if value: return value
        time.sleep(.006)
    raise TimeoutError("X11 clipboard test timed out.")

def event(kind, predicate=lambda _: True):
    while pending(d):
        buf = (c.c_long * 24)()
        next_event(d, buf)
        if Header.from_buffer(buf).type == kind and predicate(buf):
            return buf

def property_(window, atom):
    type_, fmt, n, extra, data = u(), i(), u(), u(), p()
    assert get(d, window, atom, 0, 262144, 1, 0, c.byref(type_), c.byref(fmt), c.byref(n), c.byref(extra), c.byref(data)) == 0
    assert not extra.value
    try:
        return type_.value, fmt.value, (c.string_at(data, n.value) if fmt.value == 8
                                        else list(c.cast(data, c.POINTER(u))[:n.value]) if data else [])
    finally:
        if data: x.free(data)

def begin(window):
    convert(d, clipboard, utf8, prop, window, 0)
    x.sync(d, 0)
    response = Notify.from_buffer(wait(lambda: event(31, lambda buf: Notify.from_buffer(buf).requestor == window)))
    assert response.target == utf8 and response.property == prop

def receive(rapid=False):
    begin(peer)
    assert property_(peer, prop) == (incr, 32, [len(expected)])
    x.sync(d, 0)
    result = bytearray()
    chunks = 0
    while True:
        wait(lambda: event(28, lambda buf: (e := Property.from_buffer(buf)).state == 0 and e.window == peer and e.atom == prop))
        kind, fmt, chunk = property_(peer, prop)
        x.sync(d, 0)
        assert kind == utf8 and fmt == 8
        if not chunk: break
        chunks += 1
        result.extend(chunk)
    assert bytes(result) == expected and chunks == 3

with tempfile.TemporaryDirectory() as profile:
    with subprocess.Popen([*sys.argv[1:], "--x11-large-clipboard"], env=dict(os.environ, XDG_DATA_HOME=profile)) as app:
        try:
            w = wait(lambda: x.find(d))
            assert get_owner(d, clipboard) == w
            abandoned = create(d, x.root(d), 0, 0, 1, 1, 0, 0, 0)
            begin(abandoned)
            destroy(d, abandoned)
            x.sync(d, 0)
            receive()
            set_owner(d, manager, peer, 0)
            buf = (c.c_long * 24)()
            message = x.Client.from_buffer(buf)
            message.type, message.display, message.window, message.format = 33, d, w, 32
            message.message = x.atom(d, b"WM_PROTOCOLS", 0)
            message.payload[0] = x.atom(d, b"WM_DELETE_WINDOW", 0)
            assert x.send(d, w, 0, 0, buf)
            x.sync(d, 0)
            request = Request.from_buffer(wait(lambda: event(30, lambda buf: Request.from_buffer(buf).target == save_targets)))
            assert request.owner == peer and request.requestor == w and request.selection == manager
            assert property_(w, request.property) == (4, 32, [utf8, 31])
            receive()
            set_owner(d, clipboard, peer, 0)
            answer_buffer = (c.c_long * 24)()
            answer = Notify.from_buffer(answer_buffer)
            answer.header.type, answer.header.display = 31, d
            answer.requestor, answer.selection, answer.target, answer.property, answer.time =                 w, manager, save_targets, request.property, request.time
            assert x.send(d, w, 0, 0, answer_buffer)
            x.sync(d, 0)
            assert app.wait(timeout=5) == 0 and get_owner(d, clipboard) == peer
            print("PASS: outgoing 160000-byte UTF-8 copy in three chunks, aborted peer, and clipboard manager handoff.")
        finally:
            if app.poll() is None: app.kill()
            x.close_display(d)
