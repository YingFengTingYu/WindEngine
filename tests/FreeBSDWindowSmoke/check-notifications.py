"""Run inside an isolated dbus-run-session with /usr/bin/python3 and Python GI."""
import os
import subprocess
import sys
from gi.repository import Gio, GLib

SERVICE = "org.freedesktop.Notifications"
PATH = "/org/freedesktop/Notifications"
XML = """<node><interface name="org.freedesktop.Notifications">
<method name="GetServerInformation">
<arg direction="out" type="s"/><arg direction="out" type="s"/>
<arg direction="out" type="s"/><arg direction="out" type="s"/></method>
<method name="GetCapabilities"><arg direction="out" type="as"/></method>
<method name="Notify">
<arg direction="in" type="s"/><arg direction="in" type="u"/><arg direction="in" type="s"/>
<arg direction="in" type="s"/><arg direction="in" type="s"/><arg direction="in" type="as"/>
<arg direction="in" type="a{sv}"/><arg direction="in" type="i"/><arg direction="out" type="u"/>
</method></interface></node>"""
fixture_address = os.environ.get("WINDENGINE_TEST_DBUS_ADDRESS")
bus = Gio.DBusConnection.new_for_address_sync(
    fixture_address, Gio.DBusConnectionFlags.AUTHENTICATION_CLIENT | Gio.DBusConnectionFlags.MESSAGE_BUS_CONNECTION,
    None, None) if fixture_address else Gio.bus_get_sync(Gio.BusType.SESSION, None)
bus.call_sync("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "RequestName",
              GLib.Variant("(su)", (SERVICE, 0)), None, Gio.DBusCallFlags.NONE, 1000, None)
node = Gio.DBusNodeInfo.new_for_xml(XML)
variant = None
seen = []
failure = []


def method(connection, sender, _path, _iface, name, params, request):
    try:
        if name == "GetCapabilities":
            request.return_value(GLib.Variant("(as)", (["actions"] if variant == "actions" else [],)))
        elif name == "GetServerInformation":
            request.return_value(GLib.Variant("(ssss)", ("fixture", "WindEngine", "1", "1.3")))
        elif name == "Notify":
            app, replaces, icon, title, body, actions, hints, duration = params.unpack()
            assert app == "WindEngine test" and replaces == 0 and duration == -1
            assert actions == (["default", "Open"] if variant == "actions" else [])
            seen.append((title, body))
            notification = len(seen)
            request.return_value(GLib.Variant("(u)", (notification,)))
            def emit(signal, signature, values):
                connection.emit_signal(sender, PATH, SERVICE, signal, GLib.Variant(signature, values))
            def click():
                if variant == "no-actions":
                    emit("ActionInvoked", "(us)", (notification, "default"))
                elif notification == 1:
                    emit("ActivationToken", "(us)", (notification, "fixture-token"))
                    emit("ActionInvoked", "(us)", (notification, "other-action"))
                    emit("ActionInvoked", "(us)", (notification, "default"))
                    emit("ActionInvoked", "(us)", (notification, "default"))
                else:
                    emit("NotificationClosed", "(uu)", (notification, 2))
                    emit("ActionInvoked", "(us)", (notification, "default"))
                return False
            GLib.timeout_add(30, click)
    except Exception as error:
        failure.append(error)
        request.return_dbus_error("org.windengine.Fixture.Error", str(error))


registration = bus.register_object(PATH, node.interfaces[0], method, None, None)
for variant in ("actions", "no-actions", "unavailable"):
    seen.clear()
    env = dict(os.environ)
    if variant == "unavailable":
        env.pop("DBUS_SESSION_BUS_ADDRESS", None)
    child = subprocess.Popen([*sys.argv[1:], "--notifications", variant], env=env)
    loop = GLib.MainLoop()
    def poll():
        if child.poll() is None:
            return True
        loop.quit()
        return False
    def stop():
        if child.poll() is None:
            child.kill()
        return False
    timer = GLib.timeout_add(5000, stop)
    GLib.timeout_add(10, poll)
    loop.run()
    GLib.source_remove(timer)
    assert child.wait() == 0 and not failure, failure
    if variant != "unavailable":
        assert seen == [("引号 ' 与 slash \\", "line\n2"), ("Second", "Body")], seen
print("PASS desktop fixture: send with/without actions, local-bus fallback, one-use payload and token")
