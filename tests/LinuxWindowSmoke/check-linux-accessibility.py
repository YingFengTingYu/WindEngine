"""Verify actual AT-SPI messages on a private session bus and private window server."""
import os
import subprocess
import sys
import tempfile
import time
from gi.repository import Gio, GLib

address = os.environ["DBUS_SESSION_BUS_ADDRESS"]
bus = Gio.DBusConnection.new_for_address_sync(address, Gio.DBusConnectionFlags.AUTHENTICATION_CLIENT |
                                              Gio.DBusConnectionFlags.MESSAGE_BUS_CONNECTION, None, None)
root = "/org/a11y/atspi/accessible/root"
access = "org.a11y.atspi.Accessible"

def call(owner, path, interface, method, args=None):
    return bus.call_sync(owner, path, interface, method, args, None,
                         Gio.DBusCallFlags.NONE, 500, None).unpack()

def name(owner, path):
    return call(owner, path, "org.freedesktop.DBus.Properties", "Get", GLib.Variant("(ss)", (access, "Name")))[0]

def walk(owner, path):
    yield owner, path, name(owner, path)
    for child_owner, child_path in call(owner, path, access, "GetChildren")[0]:
        yield from walk(child_owner, child_path)

with tempfile.TemporaryDirectory() as storage:
    with subprocess.Popen(sys.argv[1:], env=dict(os.environ, AT_SPI_BUS_ADDRESS=address,
                          XDG_DATA_HOME=storage, XDG_CACHE_HOME=storage)) as app:
        try:
            button = secret = None
            for _ in range(85):
                if app.poll() is not None:
                    raise RuntimeError(f"accessibility app exited prematurely: {app.returncode}")
                names = call("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "ListNames")[0]
                for owner in (n for n in names if n.startswith(":") and n != bus.get_unique_name()):
                    try:
                        if name(owner, root) != "WindEngine accessibility smoke":
                            continue
                        entries = {label: (name_owner, path) for name_owner, path, label in walk(owner, root)}
                        button, secret = entries.get("启动测试"), entries.get("密文")
                    except GLib.Error:
                        continue
                    if button and secret:
                        break
                if button and secret:
                    break
                time.sleep(.1)
            assert button and secret, "missing AT-SPI button or password field"
            assert call(*button, access, "GetRoleName") == ("push button",)
            interfaces, = call(*secret, access, "GetInterfaces")
            assert "org.a11y.atspi.Text" not in interfaces and "org.a11y.atspi.EditableText" not in interfaces
            assert call(*button, "org.a11y.atspi.Action", "DoAction", GLib.Variant("(i)", (0,))) == (True,)
            assert app.wait(timeout=8) == 0
            print("PASS: native AT-SPI discovery, button action and password redaction.")
        finally:
            if app.poll() is None:
                app.kill()
