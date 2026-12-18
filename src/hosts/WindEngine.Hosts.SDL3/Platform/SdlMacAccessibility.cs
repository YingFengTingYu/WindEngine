using WindEngine.App;
#nullable enable annotations
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Hosts.SDL3
{
    internal sealed unsafe partial class SdlMacAccessibility(Application app, nint view, nint elementClass) : IDisposable
    {
        private const string ObjC = "/usr/lib/libobjc.A.dylib";
        private static readonly ConcurrentDictionary<nint, (UiAccessibilityHost Host, int Id)> actions = new();
        private static readonly Lazy<nint> proxyClass = new(RegisterClass);
        private readonly UiAccessibilityHost host = new(app);
        private readonly Dictionary<int, nint> elements = new();
        private int[] order = [];
        private int focus;

        internal static SdlMacAccessibility? TryCreate(Application app, nint window)
        {
            if (!OperatingSystem.IsMacOS() || window == 0 || proxyClass.Value == 0)
            {
                return null;
            }

            nint content = Send(window, sel_registerName("contentView"));
            return content == 0 ? null : new(app, content, proxyClass.Value);
        }

        internal void Update(int bufferWidth, int bufferHeight, int width, int height, bool visible, bool focused)
        {
            if (!host.Update(bufferWidth, bufferHeight, visible, focused))
            {
                return;
            }

            AccessibilityTree tree = host.Snapshot;
            nint pool = Allocate(objc_getClass("NSAutoreleasePool"));
            try
            {
                nint array = Send(objc_getClass("NSMutableArray"), sel_registerName("array"));
                List<int> next = new();
                Visit(AccessibilityTree.RootId);
                if (!next.SequenceEqual(order))
                {
                    Send(view, sel_registerName("setAccessibilityChildren:"), array);
                    foreach (int id in order)
                    {
                        if (next.Contains(id))
                        {
                            continue;
                        }

                        if (elements.Remove(id, out nint removed))
                        {
                            actions.TryRemove(removed, out _);
                            Release(removed);
                        }
                    }
                    order = next.ToArray();
                    Notify(view, NativeString("AXLayoutChanged"));
                }
                if (focus != tree.Focus && elements.TryGetValue(tree.Focus, out nint target))
                {
                    Notify(target, NativeString("AXFocusedUIElementChanged"));
                }

                focus = tree.Focus;

                void Visit(int id)
                {
                    AccessibilityNode node = tree.Nodes[id];
                    if (id != AccessibilityTree.RootId && (node.Info.Role != AccessibilityRole.None ||
                        !string.IsNullOrWhiteSpace(node.Info.Name) || node.Actions.HasFlag(AccessibilityAction.Invoke)))
                    {
                        if (!elements.TryGetValue(id, out nint element))
                        {
                            elements.Add(id, element = Allocate(elementClass));
                            actions[element] = (host, id);
                            Send(element, sel_registerName("setAccessibilityParent:"), view);
                            SetBool(element, sel_registerName("setAccessibilityElement:"), 1);
                        }
                        string role = node.Info.Role switch
                        {
                            AccessibilityRole.Button => "AXButton",
                            AccessibilityRole.Toggle => "AXCheckBox",
                            AccessibilityRole.Slider => "AXSlider",
                            AccessibilityRole.Link => "AXLink",
                            AccessibilityRole.TextInput => "AXTextField",
                            AccessibilityRole.Text => "AXStaticText",
                            AccessibilityRole.ProgressBar => "AXProgressIndicator",
                            _ => "AXGroup"
                        };
                        Send(element, sel_registerName("setAccessibilityRole:"), NativeString(role));
                        Send(element, sel_registerName("setAccessibilityLabel:"), NativeString(node.Info.Name));
                        Send(element, sel_registerName("setAccessibilityHelp:"), NativeString(node.Info.Description));
                        Send(element, sel_registerName("setAccessibilitySubrole:"), NativeString(node.Info.Password ? "AXSecureTextField" : null));
                        nint value = node.Info.Password ? 0 : node.Range is { } range
                            ? SendDouble(objc_getClass("NSNumber"), sel_registerName("numberWithDouble:"), range.Value)
                            : node.Info.Checked is bool selected
                                ? SendDouble(objc_getClass("NSNumber"), sel_registerName("numberWithDouble:"), selected ? 1 : 0)
                                : NativeString(node.Info.Value ?? (node.Info.Role == AccessibilityRole.Text ? node.Info.Name : null));
                        Send(element, sel_registerName("setAccessibilityValue:"), value);
                        SetBool(element, sel_registerName("setAccessibilityEnabled:"), node.Enabled ? (byte)1 : (byte)0);
                        Rect rect = node.VisibleBounds.IsEmpty() ? node.Bounds : node.VisibleBounds;
                        double sx = (double)width / Math.Max(1, bufferWidth), sy = (double)height / Math.Max(1, bufferHeight);
                        double y = GetBool(view, sel_registerName("isFlipped")) != 0 ? rect.Y * sy : height - (rect.Y + rect.Height) * sy;
                        SetRect(element, sel_registerName("setAccessibilityFrameInParentSpace:"),
                            new NativeRect(rect.X * sx, y, rect.Width * sx, rect.Height * sy));
                        Send(array, sel_registerName("addObject:"), element);
                        next.Add(id);
                    }
                    foreach (int child in node.Children)
                    {
                        Visit(child);
                    }
                }
            }
            finally { Release(pool); }
        }

        public void Dispose()
        {
            host.Dispose();
            Send(view, sel_registerName("setAccessibilityChildren:"), 0);
            foreach (nint element in elements.Values)
            {
                actions.TryRemove(element, out _);
                Release(element);
            }
            elements.Clear();
        }

        private static nint RegisterClass()
        {
            nint parent = objc_getClass("NSAccessibilityElement");
            if (parent == 0)
            {
                return 0;
            }

            nint type = objc_allocateClassPair(parent, "WindEngineSDL3AccessibilityElement", 0);
            if (type == 0)
            {
                return objc_getClass("WindEngineSDL3AccessibilityElement");
            }

            string boolean = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "B@:" : "c@:";
            class_addMethod(type, sel_registerName("accessibilityPerformPress"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&Press, boolean);
            class_addMethod(type, sel_registerName("accessibilityPerformIncrement"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&Increment, boolean);
            class_addMethod(type, sel_registerName("accessibilityPerformDecrement"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&Decrement, boolean);
            class_addMethod(type, sel_registerName("accessibilityScrollToVisible"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&Scroll, boolean);
            objc_registerClassPair(type);
            return type;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static byte Press(nint element, nint selector)
        {
            if (!actions.TryGetValue(element, out var target) || target.Host.Snapshot?.Nodes.TryGetValue(target.Id, out var node) != true)
            {
                return 0;
            }

            AccessibilityAction action = node.Actions.HasFlag(AccessibilityAction.Toggle) ? AccessibilityAction.Toggle :
                        node.Actions.HasFlag(AccessibilityAction.Invoke) ? AccessibilityAction.Invoke : AccessibilityAction.Focus;
            return target.Host.Post(target.Id, action) ? (byte)1 : (byte)0;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static byte Scroll(nint element, nint selector) =>
            actions.TryGetValue(element, out var target) && target.Host.Post(target.Id, AccessibilityAction.ScrollIntoView) ? (byte)1 : (byte)0;

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static byte Increment(nint element, nint selector) => Adjust(element, 1);
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static byte Decrement(nint element, nint selector) => Adjust(element, -1);

        private static byte Adjust(nint element, int direction)
        {
            if (!actions.TryGetValue(element, out var target) ||
                target.Host.Snapshot?.Nodes.TryGetValue(target.Id, out var node) != true ||
                node.Range is not { ReadOnly: false } range)
            {
                return 0;
            }

            double step = range.Step > 0 ? range.Step : (range.Maximum - range.Minimum) / 10;
            return target.Host.Post(target.Id, AccessibilityAction.SetRangeValue,
                Math.Clamp(range.Value + direction * step, range.Minimum, range.Maximum)) ? (byte)1 : (byte)0;
        }

        private static nint Allocate(nint type) => Send(Send(type, sel_registerName("alloc")), sel_registerName("init"));
        private static void Release(nint obj) => Send(obj, sel_registerName("release"));
        private static nint NativeString(string? text) => text == null ? 0 :
            SendString(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), text);

        [StructLayout(LayoutKind.Sequential)]
        private readonly record struct NativeRect(double X, double Y, double Width, double Height);
        [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_getClass(string name);
        [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint sel_registerName(string name);
        [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_allocateClassPair(nint parent, string name, nuint extra);
        [LibraryImport(ObjC)] private static partial void objc_registerClassPair(nint type);
        [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
        private static partial byte class_addMethod(nint type, nint selector, nint method, string signature);
        [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Send(nint receiver, nint selector);
        [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Send(nint receiver, nint selector, nint value);
        [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint SendDouble(nint receiver, nint selector, double value);
        [LibraryImport(ObjC, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
        private static partial nint SendString(nint receiver, nint selector, string value);
        [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial byte GetBool(nint receiver, nint selector);
        [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial void SetBool(nint receiver, nint selector, byte value);
        [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial void SetRect(nint receiver, nint selector, NativeRect value);
        [LibraryImport("/System/Library/Frameworks/AppKit.framework/AppKit", EntryPoint = "NSAccessibilityPostNotification")]
        private static partial void Notify(nint element, nint notification);
    }
}
