"""Register a private desktop notification endpoint on the tester's isolated bus."""
import subprocess
import sys
import time
from gi.repository import Gio, GLib

connection = Gio.bus_get_sync(Gio.BusType.SESSION)
spec = Gio.DBusNodeInfo.new_for_xml("""<node><interface name="org.freedesktop.Notifications">
<method name="Notify"><arg type="s" direction="in"/><arg type="u" direction="in"/>
<arg type="s" direction="in"/><arg type="s" direction="in"/><arg type="s" direction="in"/>
<arg type="as" direction="in"/><arg type="a{sv}" direction="in"/><arg type="i" direction="in"/>
<arg type="u" direction="out"/></method>
<method name="GetServerInformation"><arg type="s" direction="out"/><arg type="s" direction="out"/>
<arg type="s" direction="out"/><arg type="s" direction="out"/></method>
</interface></node>""")
notifications = []

def request(_, sender, path, iface, method, args, reply, *unused):
    if method == "GetServerInformation":
        reply.return_value(GLib.Variant("(ssss)", ("fixture", "wind", "1", "1.2")))
    elif method == "Notify":
        notifications.append(args.unpack())
        reply.return_value(GLib.Variant("(u)", (1,)))

connection.register_object("/org/freedesktop/Notifications", spec.interfaces[0], request, None, None)
r = connection.call_sync("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "RequestName",
                         GLib.Variant("(su)", ("org.freedesktop.Notifications", 0)), None,
                         Gio.DBusCallFlags.NONE, 1000, None)
assert r.unpack() == (1,)
context = GLib.MainContext.default()
deadline = time.monotonic() + 12
with subprocess.Popen([*sys.argv[1:], "--notify-smoke"]) as app:
    try:
        while app.poll() is None and time.monotonic() < deadline:
            while context.pending():
                context.iteration(False)
            time.sleep(.01)
        assert app.poll() == 0
        assert len(notifications) == 1, notifications
        assert notifications[0][:5] == ("WindEngine desktop smoke", 0, "", "中文 'title'", "first\nsecond")
        print("PASS: real GIO/D-Bus setup, UTF-8 and escaped title/body; replaced and disposed reminders not delivered.")
    finally:
        if app.poll() is None:
            app.kill()
