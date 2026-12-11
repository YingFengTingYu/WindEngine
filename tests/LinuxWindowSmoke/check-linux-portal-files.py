"""Real desktop FileChooser wire traffic against a private GIO/D-Bus test service."""
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from gi.repository import Gio, GLib

conn = Gio.bus_get_sync(Gio.BusType.SESSION)
service = "org.freedesktop.portal.Desktop"
desktop = "/org/freedesktop/portal/desktop"
chooser = "org.freedesktop.portal.FileChooser"
request_iface = "org.freedesktop.portal.Request"
xml = """<node><interface name="org.freedesktop.portal.FileChooser">
<method name="OpenFile"><arg type="s" direction="in"/><arg type="s" direction="in"/>
<arg type="a{sv}" direction="in"/><arg type="o" direction="out"/></method>
<method name="SaveFile"><arg type="s" direction="in"/><arg type="s" direction="in"/>
<arg type="a{sv}" direction="in"/><arg type="o" direction="out"/></method>
</interface><interface name="org.freedesktop.portal.Request">
<method name="Close"/>
<signal name="Response"><arg type="u"/><arg type="a{sv}"/></signal>
</interface></node>"""
spec = Gio.DBusNodeInfo.new_for_xml(xml)
count = 0
closed = False
errors = []

def close_request(_conn, _sender, _path, _iface, method, _args, reply, *unused):
    global closed
    assert method == "Close"
    closed = True
    reply.return_value(None)

def request(_conn, sender, _path, _iface, method, args, reply, *unused):
    global count
    count += 1
    try:
        parent, _, options = args.unpack()
        if count <= 4:
            assert parent == "x11:abc"
        else:
            assert parent == ""
        token = options["handle_token"]
        request_path = desktop + "/request/" + sender[1:].replace(".", "_") + "/" + token
        code, results = 0, {}
        if count == 1:
            request_path += "_alternate"
            results["uris"] = GLib.Variant("as", (source.as_uri(),))
        elif count == 2:
            assert method == "SaveFile" and options["current_name"] == "建议.txt"
            results["uris"] = GLib.Variant("as", (target.as_uri(),))
        elif count == 3:
            code = 1
        elif count == 4:
            results["uris"] = GLib.Variant("as", ("https://example.invalid/unsupported",))
        elif count == 5:
            conn.register_object(request_path, spec.interfaces[1], close_request, None, None)
            reply.return_value(GLib.Variant("(o)", (request_path,)))
            return
        else:
            raise AssertionError("Unexpected request")
        # Deliberately arrive before the OpenFile/SaveFile method returns.
        conn.emit_signal(sender, request_path, request_iface, "Response", GLib.Variant("(ua{sv})", (code, results)))
        reply.return_value(GLib.Variant("(o)", (request_path,)))
    except Exception as e:
        errors.append(e)
        reply.return_dbus_error("org.windengine.Fixture.Error", str(e))

conn.register_object(desktop, spec.interfaces[0], request, None, None)
reply = conn.call_sync("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "RequestName",
                       GLib.Variant("(su)", (service, 0)), None, Gio.DBusCallFlags.NONE, 1000, None)
assert reply.unpack() == (1,)
context = GLib.MainContext.default()
with tempfile.TemporaryDirectory() as folder:
    source = Path(folder) / "读.txt"
    source.write_text("portal-open")
    target = Path(folder) / "保存.txt"
    with subprocess.Popen([*sys.argv[1:], "--portal-file-smoke"]) as app:
        try:
            deadline = time.monotonic() + 18
            while app.poll() is None and time.monotonic() < deadline:
                while context.pending():
                    context.iteration(False)
                time.sleep(.008)
            assert app.poll() == 0 and count == 5 and closed and not errors, (app.poll(), count, closed, errors)
            assert target.read_text() == "portal-save"
            print("PASS: portal request path/early response, X11 parent, UTF-8 paths and Close on cancellation.")
        finally:
            if app.poll() is None:
                app.kill()
