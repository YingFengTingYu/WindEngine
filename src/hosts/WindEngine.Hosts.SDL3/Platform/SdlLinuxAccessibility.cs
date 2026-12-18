using WindEngine.App;
#nullable enable annotations
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using static WindEngine.Hosts.SDL3.AtSpiNative;

namespace WindEngine.Hosts.SDL3
{
    internal sealed unsafe class SdlLinuxAccessibility : IDisposable
    {
        private const string Prefix = "org.a11y.atspi.";
        private const string RootPath = "/org/a11y/atspi/accessible/root";
        private const string NullObject = "('', objectpath '/org/a11y/atspi/null')";
        private const string UnknownMethod = "org.freedesktop.DBus.Error.UnknownMethod";
        private static readonly string Accessible = Prefix + "Accessible";
        private static readonly string Application = Prefix + "Application";
        private static readonly string Component = Prefix + "Component";
        private static readonly string Action = Prefix + "Action";
        private static readonly string Value = Prefix + "Value";
        private static readonly string Text = Prefix + "Text";
        private static readonly string EditableText = Prefix + "EditableText";

        private readonly UiAccessibilityHost host;
        private readonly string title;
        private readonly nint connection, context, interfaces;
        private readonly string bus;
        private readonly Dictionary<int, uint[]> registrations = new();
        private readonly GCHandle handle;
        private AccessibilityTree? previous;
        private string desktop = "('org.a11y.atspi.Registry', objectpath '/org/a11y/atspi/accessible/root')";
        private Rect window;
        private int applicationId;
        private bool disposed;

        private SdlLinuxAccessibility(Application app, string title, nint connection, nint context, nint interfaces)
        {
            host = new(app);
            this.title = title;
            this.connection = connection;
            this.context = context;
            this.interfaces = interfaces;
            bus = Str(g_dbus_connection_get_unique_name(connection));
            handle = GCHandle.Alloc(this);
        }

        internal static SdlLinuxAccessibility? TryCreate(Application app, string title)
        {
            if (!OperatingSystem.IsLinux())
            {
                return null;
            }

            nint connection = 0, context = 0, interfaces = 0;
            bool transferred = false;
            try
            {
                string? address = Environment.GetEnvironmentVariable("AT_SPI_BUS_ADDRESS");
                if (string.IsNullOrEmpty(address))
                {
                    nint session = g_bus_get_sync(2, 0, 0); // G_BUS_TYPE_SESSION
                    if (session == 0)
                    {
                        return null;
                    }

                    try
                    {
                        nint reply = g_dbus_connection_call_sync(session, "org.a11y.Bus", "/org/a11y/bus",
                            "org.a11y.Bus", "GetAddress", 0, 0, 0, 400, 0, 0);
                        if (reply == 0)
                        {
                            return null;
                        }

                        try { address = Child(reply, 0, value => Str(g_variant_get_string(value, 0))); }
                        finally { g_variant_unref(reply); }
                    }
                    finally { g_object_unref(session); }
                }
                if (string.IsNullOrEmpty(address))
                {
                    return null;
                }

                context = g_main_context_new();
                g_main_context_push_thread_default(context);
                try { connection = g_dbus_connection_new_for_address_sync(address, 1 | 8, 0, 0, 0); }
                finally { g_main_context_pop_thread_default(context); }
                if (connection == 0)
                {
                    return null;
                }

                interfaces = g_dbus_node_info_new_for_xml(Introspection, 0);
                if (interfaces == 0)
                {
                    return null;
                }

                var instance = new SdlLinuxAccessibility(app, title, connection, context, interfaces);
                transferred = true;
                instance.Register(0, [Accessible, Application]);
                return instance;
            }
            catch (DllNotFoundException) { return null; }
            catch (EntryPointNotFoundException) { return null; }
            finally
            {
                if (!transferred)
                {
                    if (interfaces != 0)
                    {
                        g_dbus_node_info_unref(interfaces);
                    }

                    if (connection != 0)
                    {
                        g_object_unref(connection);
                    }

                    if (context != 0)
                    {
                        g_main_context_unref(context);
                    }
                }
            }
        }

        internal void Update(int width, int height, Rect window, bool visible, bool focused)
        {
            this.window = window;
            if (host.Update(width, height, visible, focused))
            {
                AccessibilityTree snapshot = host.Snapshot;
                foreach (var node in snapshot.Nodes.Values)
                {
                    if (registrations.ContainsKey(node.Id))
                    {
                        continue;
                    }

                    Register(node.Id, NodeInterfaces(node));
                }
                foreach (int id in registrations.Keys.Where(id => id != 0 && !snapshot.Nodes.ContainsKey(id)).ToArray())
                {
                    foreach (uint registration in registrations[id])
                    {
                        g_dbus_connection_unregister_object(connection, registration);
                    }

                    registrations.Remove(id);
                }
                if (previous == null)
                {
                    Embed();
                }
                else
                {
                    NotifyChanges(previous, snapshot);
                }

                previous = snapshot;
            }
            for (int index = 0; index < 32 && g_main_context_iteration(context, 0) != 0; index++) { }
        }

        private void Register(int id, string[] names)
        {
            VTable table = new() { Method = &Method, GetProperty = &Property, SetProperty = &SetProperty };
            string path = PathOf(id);
            nint data = GCHandle.ToIntPtr(handle);
            uint[] registered = new uint[names.Length];
            g_main_context_push_thread_default(context);
            try
            {
                for (int i = 0; i < names.Length; i++)
                {
                    registered[i] = g_dbus_connection_register_object(connection, path,
                                    g_dbus_node_info_lookup_interface(interfaces, names[i]), &table, data, 0, 0);
                }
            }
            finally { g_main_context_pop_thread_default(context); }
            registrations.Add(id, registered.Where(id => id != 0).ToArray());
        }

        private void Embed()
        {
            // The registry calls back to set Application.Id before returning its own reference.
            nint reference = g_object_ref(connection);
            _ = Task.Run(() =>
            {
                try
                {
                    nint reply = g_dbus_connection_call_sync(reference, "org.a11y.atspi.Registry", RootPath,
                        Prefix + "Socket", "Embed", Parse(Tuple(Object(0))), 0, 0, 1500, 0, 0);
                    if (reply == 0)
                    {
                        return;
                    }

                    try
                    {
                        string parent = Child(reply, 0, pair =>
                            $"({Child(pair, 0, name => Quote(Str(g_variant_get_string(name, 0))))}, objectpath {Child(pair, 1, path => Quote(Str(g_variant_get_string(path, 0))))})");
                        Volatile.Write(ref desktop, parent);
                    }
                    finally { g_variant_unref(reply); }
                }
                finally { g_object_unref(reference); }
            });
        }

        private void NotifyChanges(AccessibilityTree old, AccessibilityTree current)
        {
            foreach (var node in current.Nodes.Values)
            {
                if (!old.Nodes.TryGetValue(node.Id, out var before))
                {
                    continue;
                }

                if (before.Info.Name != node.Info.Name)
                {
                    Emit(node.Id, "PropertyChange", "accessible-name", 0);
                }

                if (before.Range?.Value != node.Range?.Value || before.Info.Value != node.Info.Value)
                {
                    Emit(node.Id, "PropertyChange", "accessible-value", 0);
                }

                if (before.Caret != node.Caret && node.Caret >= 0)
                {
                    Emit(node.Id, "TextCaretMoved", "", TextCaret(node));
                }

                if (before.Info.Checked != node.Info.Checked)
                {
                    Emit(node.Id, "StateChanged", "checked", node.Info.Checked == true ? 1 : 0);
                }

                if (!before.Children.AsSpan().SequenceEqual(node.Children))
                {
                    foreach (int child in before.Children.Except(node.Children))
                    {
                        Emit(node.Id, "ChildrenChanged", "remove", Array.IndexOf(before.Children, child), Object(child));
                    }

                    foreach (int child in node.Children.Except(before.Children))
                    {
                        Emit(node.Id, "ChildrenChanged", "add", Array.IndexOf(node.Children, child), Object(child));
                    }
                }
            }
            if (old.Focus == current.Focus)
            {
                return;
            }

            if (old.Focus != 0 && current.Nodes.ContainsKey(old.Focus))
            {
                Emit(old.Focus, "StateChanged", "focused", 0);
            }

            if (current.Focus != 0)
            {
                Emit(current.Focus, "StateChanged", "focused", 1);
            }
        }

        private void Emit(int id, string signal, string detail, int number, string value = "0")
        {
            nint args = Parse($"({Quote(detail)}, {number}, 0, <{value}>, @a{{sv}} {{}})");
            if (args != 0)
            {
                g_dbus_connection_emit_signal(connection, 0, PathOf(id), Prefix + "Event.Object", signal, args, 0);
            }
        }

        private static string[] NodeInterfaces(AccessibilityNode node)
        {
            List<string> names = [Accessible, Component];
            if (InvokeAction(node) != AccessibilityAction.None)
            {
                names.Add(Action);
            }

            if (node.Range != null)
            {
                names.Add(Value);
            }

            if (node.Caret >= 0)
            {
                names.Add(Text);
            }

            if (node.Actions.HasFlag(AccessibilityAction.SetText))
            {
                names.Add(EditableText);
            }

            return names.ToArray();
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Method(nint connection, nint sender, nint path, nint iface, nint method,
            nint parameters, nint invocation, nint data)
        {
            try
            {
                var self = (SdlLinuxAccessibility)GCHandle.FromIntPtr(data).Target!;
                string? result = self.Call(IdOf(Str(path)), Str(iface), Str(method), parameters);
                nint value = result == null ? 0 : Parse(result);
                if (value != 0)
                {
                    g_dbus_method_invocation_return_value(invocation, value);
                }
                else
                {
                    g_dbus_method_invocation_return_dbus_error(invocation, UnknownMethod, "Unsupported accessibility method");
                }
            }
            catch (Exception) { g_dbus_method_invocation_return_dbus_error(invocation, "org.freedesktop.DBus.Error.Failed", "Accessibility request failed"); }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static nint Property(nint connection, nint sender, nint path, nint iface, nint property, nint error, nint data)
        {
            try
            {
                var self = (SdlLinuxAccessibility)GCHandle.FromIntPtr(data).Target!;
                string? value = self.ReadProperty(IdOf(Str(path)), Str(iface), Str(property));
                return value == null ? 0 : Parse(value);
            }
            catch (Exception) { return 0; }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static int SetProperty(nint connection, nint sender, nint path, nint iface, nint property, nint value, nint error, nint data)
        {
            try
            {
                var self = (SdlLinuxAccessibility)GCHandle.FromIntPtr(data).Target!;
                if (Str(iface) == Application && Str(property) == "Id") { self.applicationId = g_variant_get_int32(value); return 1; }
                return Str(iface) == Value && Str(property) == "CurrentValue" &&
                    self.host.Post(IdOf(Str(path)), AccessibilityAction.SetRangeValue, g_variant_get_double(value)) ? 1 : 0;
            }
            catch (Exception) { return 0; }
        }

        private string? Call(int id, string iface, string method, nint args)
        {
            var snapshot = host.Snapshot;
            AccessibilityNode? node = null;
            if (id != 0 && snapshot?.Nodes.TryGetValue(id, out node) != true)
            {
                return null;
            }

            int[] children = id == 0 ? (snapshot == null ? [] : [AccessibilityTree.RootId]) : node!.Children;
            if (iface == Accessible)
            {
                var role = Role(id, node);
                return method switch
                {
                    "GetChildAtIndex" => Tuple(Child(args, 0, g_variant_get_int32) is int index && (uint)index < (uint)children.Length ? Object(children[index]) : NullObject),
                    "GetChildren" => Tuple($"@a(so) [{string.Join(", ", children.Select(Object))}]"),
                    "GetIndexInParent" => Tuple(node == null ? "-1" : node.Parent == 0 ? "0" :
                        Array.IndexOf(snapshot!.Nodes[node.Parent].Children, id).ToString(CultureInfo.InvariantCulture)),
                    "GetRelationSet" => "(@a(ua(so)) [],)",
                    "GetRole" => Tuple($"uint32 {role.Number}"),
                    "GetRoleName" or "GetLocalizedRoleName" => Tuple(Quote(role.Name)),
                    "GetState" => Tuple(States(node, snapshot?.Focus ?? 0)),
                    "GetAttributes" => "(@a{ss} {},)",
                    "GetApplication" => Tuple(Object(0)),
                    "GetInterfaces" => Tuple($"@as [{string.Join(", ", (node == null ? new[] { Accessible, Application } : NodeInterfaces(node)).Select(Quote))}]"),
                    _ => null
                };
            }
            if (iface == Application)
            {
                return method switch
                {
                    "GetLocale" => Tuple(Quote(CultureInfo.CurrentUICulture.Name)),
                    "GetApplicationBusAddress" => "('',)",
                    _ => null
                };
            }

            if (node == null || snapshot == null)
            {
                return null;
            }

            if (iface == Component)
            {
                uint coordinateType = method switch
                {
                    "Contains" or "GetAccessibleAtPoint" => Child(args, 2, g_variant_get_uint32),
                    "GetExtents" or "GetPosition" => Child(args, 0, g_variant_get_uint32),
                    _ => 1
                };
                Rect bounds = Bounds(node, snapshot, coordinateType);
                return method switch
                {
                    "Contains" => Tuple(Boolean(bounds.Contains(Child(args, 0, g_variant_get_int32), Child(args, 1, g_variant_get_int32)))),
                    "GetAccessibleAtPoint" => Tuple(AtPoint(node, snapshot, coordinateType, args)),
                    "GetExtents" => Tuple($"({bounds.X}, {bounds.Y}, {bounds.Width}, {bounds.Height})"),
                    "GetPosition" => $"({bounds.X}, {bounds.Y})",
                    "GetSize" => $"({bounds.Width}, {bounds.Height})",
                    "GetLayer" => "(uint32 3,)",
                    "GetMDIZOrder" => "(int16 0,)",
                    "GrabFocus" => Tuple(Boolean(host.Post(id, AccessibilityAction.Focus))),
                    "GetAlpha" => "(1.0,)",
                    "ScrollTo" or "ScrollToPoint" => Tuple(Boolean(host.Post(id, AccessibilityAction.ScrollIntoView))),
                    "SetExtents" or "SetPosition" or "SetSize" => "(false,)",
                    _ => null
                };
            }
            if (iface == Action)
            {
                string name = InvokeAction(node) == AccessibilityAction.Toggle ? "toggle" : "click";
                return method switch
                {
                    "GetName" or "GetLocalizedName" or "GetDescription" => Tuple(Quote(name)),
                    "GetKeyBinding" => "('',)",
                    "GetActions" => Tuple($"@a(sss) [({Quote(name)}, {Quote(name)}, '')]"),
                    "DoAction" => Tuple(Boolean(Child(args, 0, g_variant_get_int32) == 0 && host.Post(id, InvokeAction(node)))),
                    _ => null
                };
            }
            if (iface == Text && node.Caret >= 0)
            {
                Rune[] text = (node.Info.Value ?? "").EnumerateRunes().ToArray();
                int start = Child(args, 0, g_variant_get_int32);
                if (method == "GetCharacterAtOffset")
                {
                    return Tuple(((uint)start < (uint)text.Length ? text[start].Value : -1).ToString(CultureInfo.InvariantCulture));
                }

                if (method == "GetText")
                {
                    int end = Child(args, 1, g_variant_get_int32);
                    start = Math.Clamp(start, 0, text.Length);
                    end = end == -1 ? text.Length : Math.Clamp(end, start, text.Length);
                    return Tuple(Quote(string.Concat(text[start..end].Select(static character => character.ToString()))));
                }
            }
            return iface == EditableText && method == "SetTextContents"
                ? Tuple(Boolean(host.Post(id, AccessibilityAction.SetText, text: Child(args, 0, value => Str(g_variant_get_string(value, 0))))))
                : null;
        }

        private string? ReadProperty(int id, string iface, string property)
        {
            var snapshot = host.Snapshot;
            AccessibilityNode? node = null;
            if (id != 0 && snapshot?.Nodes.TryGetValue(id, out node) != true)
            {
                return null;
            }

            if (property == "version" || property == "InterfaceVersion")
            {
                return "uint32 1";
            }

            if (iface == Accessible)
            {
                return property switch
                {
                    "Name" => Quote(id <= AccessibilityTree.RootId ? title : node!.Info.Name),
                    "Description" => Quote(node?.Info.Description ?? (node?.Info.Password == false ? node.Info.Value : null)),
                    "Parent" => id == 0 ? Volatile.Read(ref desktop) : Object(node!.Parent),
                    "ChildCount" => (node?.Children.Length ?? (snapshot == null ? 0 : 1)).ToString(CultureInfo.InvariantCulture),
                    "Locale" => Quote(CultureInfo.CurrentUICulture.Name),
                    "AccessibleId" => Quote(id.ToString(CultureInfo.InvariantCulture)),
                    "HelpText" => Quote(node?.Info.Description),
                    _ => null
                };
            }

            if (iface == Application)
            {
                return property switch
                {
                    "ToolkitName" => "'WindEngine'",
                    "Version" or "ToolkitVersion" or "AtspiVersion" => "'1.0'",
                    "Id" => applicationId.ToString(CultureInfo.InvariantCulture),
                    _ => null
                };
            }

            if (iface == Action && property == "NActions")
            {
                return "1";
            }

            if (iface == Text && node is { Caret: >= 0 })
            {
                return property switch
                {
                    "CharacterCount" => (node.Info.Value ?? "").EnumerateRunes().Count().ToString(CultureInfo.InvariantCulture),
                    "CaretOffset" => TextCaret(node).ToString(CultureInfo.InvariantCulture),
                    _ => null
                };
            }

            if (iface != Value || node?.Range is not { } range)
            {
                return null;
            }

            return property switch
            {
                "CurrentValue" => Number(range.Value),
                "MinimumValue" => Number(range.Minimum),
                "MaximumValue" => Number(range.Maximum),
                "MinimumIncrement" => Number(range.Step),
                "Text" => Quote(node.Info.Value),
                _ => null
            };
        }

        private string AtPoint(AccessibilityNode node, AccessibilityTree tree, uint coordinates, nint args)
        {
            Rect bounds = Bounds(node, tree, coordinates);
            if (!bounds.Contains(Child(args, 0, g_variant_get_int32), Child(args, 1, g_variant_get_int32)))
            {
                return NullObject;
            }

            double sx = (double)tree.Nodes[AccessibilityTree.RootId].Bounds.Width / Math.Max(1, window.Width);
            double sy = (double)tree.Nodes[AccessibilityTree.RootId].Bounds.Height / Math.Max(1, window.Height);
            int hit = tree.HitTest(node.VisibleBounds.X + (Child(args, 0, g_variant_get_int32) - bounds.X) * sx,
                node.VisibleBounds.Y + (Child(args, 1, g_variant_get_int32) - bounds.Y) * sy);
            return hit == 0 ? NullObject : Object(hit);
        }

        private Rect Bounds(AccessibilityNode node, AccessibilityTree tree, uint coordinates)
        {
            Rect viewport = tree.Nodes[AccessibilityTree.RootId].Bounds;
            double sx = (double)window.Width / Math.Max(1, viewport.Width);
            double sy = (double)window.Height / Math.Max(1, viewport.Height);
            Rect bounds = node.VisibleBounds;
            Rect parent = coordinates == 2 && node.Parent != 0 ? tree.Nodes[node.Parent].Bounds : default;
            return new((coordinates == 0 ? window.X : 0) + (int)((bounds.X - parent.X) * sx),
                (coordinates == 0 ? window.Y : 0) + (int)((bounds.Y - parent.Y) * sy),
                (int)Math.Ceiling(bounds.Width * sx), (int)Math.Ceiling(bounds.Height * sy));
        }

        private static string States(AccessibilityNode? node, int focus)
        {
            ulong state = 0;
            if (node?.Enabled != false)
            {
                state |= (1ul << 8) | (1ul << 24);
            }

            if (node?.VisibleBounds.IsEmpty() != true)
            {
                state |= (1ul << 25) | (1ul << 30);
            }

            if (node?.Focusable == true)
            {
                state |= 1ul << 11;
            }

            if (node != null && node.Id == focus)
            {
                state |= 1ul << 12;
            }

            if (node?.Info.Checked != null)
            {
                state |= 1ul << 41;
            }

            if (node?.Info.Checked == true)
            {
                state |= 1ul << 4;
            }

            if (node?.Actions.HasFlag(AccessibilityAction.SetText) == true)
            {
                state |= 1ul << 7;
            }

            return $"@au [{(uint)state}, {(uint)(state >> 32)}]";
        }

        private static (int Number, string Name) Role(int id, AccessibilityNode? node) => id switch
        {
            0 => (75, "application"),
            AccessibilityTree.RootId => (23, "frame"),
            _ => node!.Info.Role switch
            {
                AccessibilityRole.Button => (43, "push button"),
                AccessibilityRole.Toggle => (7, "check box"),
                AccessibilityRole.Text => (29, "label"),
                AccessibilityRole.TextInput when node.Info.Password => (40, "password text"),
                AccessibilityRole.TextInput => (61, "text"),
                AccessibilityRole.Link => (88, "link"),
                AccessibilityRole.Dialog => (16, "dialog"),
                AccessibilityRole.Item => (31, "list"),
                AccessibilityRole.ProgressBar => (42, "progress bar"),
                AccessibilityRole.Slider => (51, "slider"),
                _ => (39, "panel")
            }
        };

        private static AccessibilityAction InvokeAction(AccessibilityNode node) =>
            node.Actions.HasFlag(AccessibilityAction.Toggle) ? AccessibilityAction.Toggle :
            node.Actions.HasFlag(AccessibilityAction.Invoke) ? AccessibilityAction.Invoke : AccessibilityAction.None;

        private static T Child<T>(nint variant, int index, Func<nint, T> read)
        {
            nint child = g_variant_get_child_value(variant, (nuint)index);
            try { return read(child); }
            finally { g_variant_unref(child); }
        }

        private static string PathOf(int id) => id == 0 ? RootPath : $"/org/a11y/atspi/accessible/{id}";
        private static int IdOf(string path) => path == RootPath ? 0 : int.TryParse(path.AsSpan(path.LastIndexOf('/') + 1), out int id) ? id : -1;
        private string Object(int id) => $"({Quote(bus)}, objectpath {Quote(PathOf(id))})";
        private static nint Parse(string text) => g_variant_parse(0, text, 0, 0, 0);
        private static string Str(nint value) => Marshal.PtrToStringUTF8(value) ?? string.Empty;
        private static string Tuple(string value) => $"({value},)";
        private static int TextCaret(AccessibilityNode node)
        {
            string value = node.Info.Value ?? "";
            return value[..Math.Min(node.Caret, value.Length)].EnumerateRunes().Count();
        }

        private static string Number(double value) => $"double {(double.IsFinite(value) ? value : 0).ToString("R", CultureInfo.InvariantCulture)}";
        private static string Boolean(bool value) => value ? "true" : "false";
        private static string Quote(string? value) => "'" + (value ?? "").Replace("\0", "").Replace("\\", "\\\\")
            .Replace("'", "\\'").Replace("\n", "\\n").Replace("\r", "\\r") + "'";

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            host.Dispose();
            foreach (uint id in registrations.Values.SelectMany(values => values))
            {
                g_dbus_connection_unregister_object(connection, id);
            }

            g_dbus_connection_close_sync(connection, 0, 0);
            g_object_unref(connection);
            g_dbus_node_info_unref(interfaces);
            g_main_context_unref(context);
            handle.Free();
        }

        private const string Introspection = """
        <node>
          <interface name="org.a11y.atspi.Accessible">
            <property name="version" type="u" access="read"/>
            <property name="Name" type="s" access="read"/><property name="Description" type="s" access="read"/>
            <property name="Parent" type="(so)" access="read"/><property name="ChildCount" type="i" access="read"/>
            <property name="Locale" type="s" access="read"/><property name="AccessibleId" type="s" access="read"/>
            <property name="HelpText" type="s" access="read"/>
            <method name="GetChildAtIndex"><arg type="i" direction="in"/><arg type="(so)" direction="out"/></method>
            <method name="GetChildren"><arg type="a(so)" direction="out"/></method>
            <method name="GetIndexInParent"><arg type="i" direction="out"/></method>
            <method name="GetRelationSet"><arg type="a(ua(so))" direction="out"/></method>
            <method name="GetRole"><arg type="u" direction="out"/></method>
            <method name="GetRoleName"><arg type="s" direction="out"/></method>
            <method name="GetLocalizedRoleName"><arg type="s" direction="out"/></method>
            <method name="GetState"><arg type="au" direction="out"/></method>
            <method name="GetAttributes"><arg type="a{ss}" direction="out"/></method>
            <method name="GetApplication"><arg type="(so)" direction="out"/></method>
            <method name="GetInterfaces"><arg type="as" direction="out"/></method>
          </interface>
          <interface name="org.a11y.atspi.Application">
            <property name="ToolkitName" type="s" access="read"/><property name="Version" type="s" access="read"/>
            <property name="ToolkitVersion" type="s" access="read"/><property name="AtspiVersion" type="s" access="read"/>
            <property name="InterfaceVersion" type="u" access="read"/><property name="Id" type="i" access="readwrite"/>
            <method name="GetLocale"><arg type="u" direction="in"/><arg type="s" direction="out"/></method>
            <method name="GetApplicationBusAddress"><arg type="s" direction="out"/></method>
          </interface>
          <interface name="org.a11y.atspi.Component">
            <property name="version" type="u" access="read"/>
            <method name="Contains"><arg type="i" direction="in"/><arg type="i" direction="in"/><arg type="u" direction="in"/><arg type="b" direction="out"/></method>
            <method name="GetAccessibleAtPoint"><arg type="i" direction="in"/><arg type="i" direction="in"/><arg type="u" direction="in"/><arg type="(so)" direction="out"/></method>
            <method name="GetExtents"><arg type="u" direction="in"/><arg type="(iiii)" direction="out"/></method>
            <method name="GetPosition"><arg type="u" direction="in"/><arg type="i" direction="out"/><arg type="i" direction="out"/></method>
            <method name="GetSize"><arg type="i" direction="out"/><arg type="i" direction="out"/></method>
            <method name="GetLayer"><arg type="u" direction="out"/></method>
            <method name="GetMDIZOrder"><arg type="n" direction="out"/></method>
            <method name="GrabFocus"><arg type="b" direction="out"/></method>
            <method name="GetAlpha"><arg type="d" direction="out"/></method>
            <method name="ScrollTo"><arg type="u" direction="in"/><arg type="b" direction="out"/></method>
            <method name="ScrollToPoint"><arg type="u" direction="in"/><arg type="i" direction="in"/><arg type="i" direction="in"/><arg type="b" direction="out"/></method>
          </interface>
          <interface name="org.a11y.atspi.Action">
            <property name="version" type="u" access="read"/><property name="NActions" type="i" access="read"/>
            <method name="GetDescription"><arg type="i" direction="in"/><arg type="s" direction="out"/></method>
            <method name="GetName"><arg type="i" direction="in"/><arg type="s" direction="out"/></method>
            <method name="GetLocalizedName"><arg type="i" direction="in"/><arg type="s" direction="out"/></method>
            <method name="GetKeyBinding"><arg type="i" direction="in"/><arg type="s" direction="out"/></method>
            <method name="GetActions"><arg type="a(sss)" direction="out"/></method>
            <method name="DoAction"><arg type="i" direction="in"/><arg type="b" direction="out"/></method>
          </interface>
          <interface name="org.a11y.atspi.Value">
            <property name="version" type="u" access="read"/>
            <property name="MinimumValue" type="d" access="read"/><property name="MaximumValue" type="d" access="read"/>
            <property name="MinimumIncrement" type="d" access="read"/><property name="CurrentValue" type="d" access="readwrite"/>
            <property name="Text" type="s" access="read"/>
          </interface>
          <interface name="org.a11y.atspi.Text">
            <property name="version" type="u" access="read"/>
            <property name="CharacterCount" type="i" access="read"/>
            <property name="CaretOffset" type="i" access="read"/>
            <method name="GetText"><arg type="i" direction="in"/><arg type="i" direction="in"/><arg type="s" direction="out"/></method>
            <method name="GetCharacterAtOffset"><arg type="i" direction="in"/><arg type="i" direction="out"/></method>
          </interface>
          <interface name="org.a11y.atspi.EditableText">
            <property name="version" type="u" access="read"/>
            <method name="SetTextContents"><arg type="s" direction="in"/><arg type="b" direction="out"/></method>
          </interface>
        </node>
        """;
    }
}
