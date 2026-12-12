using WindEngine.App;
#nullable enable annotations
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.OpenHarmony;

internal sealed unsafe partial class HarmonyAccessibility : IDisposable
{
    private const string AceLibrary = "libace_ndk.z.so";
    private const int Click = 0x10, GainFocus = 0x40, ClearFocus = 0x80;
    private const int Forward = 0x100, Backward = 0x200, EditText = 0x4000;
    private const int ContentChanged = 0x800, FocusGained = 0x8000, FocusCleared = 0x10000;
    private static readonly byte[] EmptyActionDescription = GC.AllocateArray<byte>(1, pinned: true);
    private readonly UiAccessibilityHost host;
    private readonly nint provider;
    private readonly Delegate[] callbacks;
    private volatile int focused;
    private int notifiedFocus;
    private int x, y;
    private volatile bool disposed;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ById(long id, int mode, int request, nint list);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ByText(long id, nint text, int request, nint list);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FindFocus(long id, int type, int request, nint result);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Execute(long id, int action, nint arguments, int request);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Clear();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Cursor(long id, int request, nint result);
    [StructLayout(LayoutKind.Sequential)]
    private record struct Callbacks(nint Id, nint Text, nint Focus, nint Next, nint Execute, nint Clear, nint Cursor);
    [StructLayout(LayoutKind.Sequential)] private record struct NativeRect(int Left, int Top, int Right, int Bottom);
    [StructLayout(LayoutKind.Sequential)] private record struct Operation(int Action, nint Description);
    [StructLayout(LayoutKind.Sequential)] private record struct Range(double Minimum, double Maximum, double Current);

    private HarmonyAccessibility(Application app, nint provider)
    {
        host = new(app);
        this.provider = provider;
        callbacks = [new ById(QueryId), new ByText(QueryText), new FindFocus(QueryFocus), new FindFocus(QueryNext),
            new Execute(Perform), new Clear(() => { focused = 0; return 0; }), new Cursor((_, _, _) => -1)];
    }

    internal static HarmonyAccessibility? TryCreate(Application app, OH_NativeXComponent* component)
    {
        try
        {
            if (GetProvider(component, out nint provider) != 0 || provider == 0) return null;
            var bridge = new HarmonyAccessibility(app, provider);
            nint[] entries = bridge.callbacks.Select(Marshal.GetFunctionPointerForDelegate).ToArray();
            Callbacks table = new(entries[0], entries[1], entries[2], entries[3], entries[4], entries[5], entries[6]);
            return Register(provider, ref table) == 0 ? bridge : null;
        }
        catch (EntryPointNotFoundException) { return null; } // The XComponent API requires API 13.
    }

    internal void Update(OH_NativeXComponent* component, nint window, int width, int height, bool active)
    {
        if (disposed) return;
        if (window != 0 && GetOffset(component, window, out double left, out double top) == 0)
        {
            Volatile.Write(ref x, (int)Math.Round(left));
            Volatile.Write(ref y, (int)Math.Round(top));
        }
        bool changed = host.Update(width, height, window != 0, active);
        if (host.Snapshot is not { } snapshot) return;
        if (focused != 0 && !snapshot.Nodes.ContainsKey(focused)) focused = 0;
        if (changed) Notify(ContentChanged, snapshot.Nodes[AccessibilityTree.RootId], snapshot.Focus);
        if (focused != notifiedFocus)
        {
            if (snapshot.Nodes.TryGetValue(notifiedFocus, out var old)) Notify(FocusCleared, old, snapshot.Focus);
            notifiedFocus = focused;
            if (snapshot.Nodes.TryGetValue(notifiedFocus, out var next)) Notify(FocusGained, next, snapshot.Focus);
        }
    }

    private int QueryId(long id, int mode, int request, nint list) => Guard(() =>
    {
        if (host.Snapshot is not { } snapshot || !snapshot.Nodes.TryGetValue(Id(id), out var node)) return -1;
        HashSet<int> added = new();
        if (!Add(node)) return -3;
        if ((mode & 1) != 0)
            for (int parent = node.Parent; parent != 0; parent = snapshot.Nodes[parent].Parent)
                if (!Add(snapshot.Nodes[parent])) return -3;
        if ((mode & 2) != 0 && node.Parent != 0)
            foreach (int sibling in snapshot.Nodes[node.Parent].Children)
                if (!Add(snapshot.Nodes[sibling])) return -3;
        if ((mode & (4 | 8)) != 0 && !Children(node, (mode & 8) != 0)) return -3;
        return 0;

        bool Add(AccessibilityNode value)
        {
            if (!added.Add(value.Id)) return true;
            nint element = AddElement(list);
            if (element == 0) return false;
            Describe(element, value, snapshot.Focus);
            return true;
        }

        bool Children(AccessibilityNode value, bool recursive)
        {
            foreach (int child in value.Children)
                if (!Add(snapshot.Nodes[child]) || (recursive && !Children(snapshot.Nodes[child], true))) return false;
            return true;
        }
    });

    private int QueryText(long id, nint text, int request, nint list) => Guard(() =>
    {
        if (host.Snapshot is not { } tree || !tree.Nodes.TryGetValue(Id(id), out var root)) return -1;
        string search = Marshal.PtrToStringUTF8(text) ?? string.Empty;
        return Search(root) ? 0 : -3;

        bool Search(AccessibilityNode node)
        {
            if ((node.Info.Name?.Contains(search, StringComparison.OrdinalIgnoreCase) == true) ||
                (!node.Info.Password && node.Info.Value?.Contains(search, StringComparison.OrdinalIgnoreCase) == true))
            {
                nint element = AddElement(list);
                if (element == 0) return false;
                Describe(element, node, tree.Focus);
            }
            foreach (int child in node.Children)
                if (!Search(tree.Nodes[child])) return false;
            return true;
        }
    });

    private int QueryFocus(long id, int type, int request, nint info) => Guard(() =>
    {
        if (host.Snapshot is not { } tree || !tree.Nodes.TryGetValue(type == 2 ? focused : tree.Focus, out var node))
            return -1;
        Describe(info, node, tree.Focus);
        return 0;
    });

    private int QueryNext(long id, int direction, int request, nint info) => Guard(() =>
    {
        if (host.Snapshot is not { } tree) return -1;
        var sequence = ReadingOrder(AccessibilityTree.RootId).Where(node => node.Id != AccessibilityTree.RootId &&
            node.Enabled && !node.VisibleBounds.IsEmpty()).ToArray();
        int index = Array.FindIndex(sequence, node => node.Id == Id(id));
        AccessibilityNode? next;
        if (direction is 16 or 32 || index < 0)
        {
            int neighbor = (direction == 32 && index < 0 ? sequence.Length : index) + (direction == 32 ? -1 : 1);
            next = (uint)neighbor < (uint)sequence.Length ? sequence[neighbor] : null;
        }
        else
        {
            Rect bounds = sequence[index].VisibleBounds;
            next = sequence.Where(node => node.Id != Id(id) && InDirection(node.VisibleBounds, bounds, direction))
                .MinBy(node => Distance(node.VisibleBounds, bounds));
        }
        if (next == null) return -1;
        Describe(info, next, tree.Focus);
        return 0;

        IEnumerable<AccessibilityNode> ReadingOrder(int key)
        {
            var node = tree.Nodes[key];
            yield return node;
            foreach (int child in node.Children)
                foreach (var descendant in ReadingOrder(child)) yield return descendant;
        }
    });

    private static bool InDirection(Rect candidate, Rect origin, int direction) => direction switch
    {
        1 => candidate.Y + candidate.Height / 2 < origin.Y + origin.Height / 2,
        2 => candidate.Y + candidate.Height / 2 > origin.Y + origin.Height / 2,
        4 => candidate.X + candidate.Width / 2 < origin.X + origin.Width / 2,
        8 => candidate.X + candidate.Width / 2 > origin.X + origin.Width / 2,
        _ => false
    };

    private static double Distance(Rect candidate, Rect origin)
    {
        double dx = candidate.X - origin.X + (candidate.Width - origin.Width) / 2.0;
        double dy = candidate.Y - origin.Y + (candidate.Height - origin.Height) / 2.0;
        return dx * dx + dy * dy;
    }

    private int Perform(long id, int action, nint arguments, int request) => Guard(() =>
    {
        int key = Id(id);
        if (host.Snapshot?.Nodes.TryGetValue(key, out var node) != true) return -1;
        if (action == GainFocus)
        {
            focused = key;
            if (node.VisibleBounds.IsEmpty()) host.Post(key, AccessibilityAction.ScrollIntoView);
            return 0;
        }
        if (action == ClearFocus && focused == key) { focused = 0; return 0; }
        if (action == Click)
        {
            var operation = node.Actions.HasFlag(AccessibilityAction.Toggle) ? AccessibilityAction.Toggle :
                node.Actions.HasFlag(AccessibilityAction.Invoke) ? AccessibilityAction.Invoke : AccessibilityAction.Focus;
            return host.Post(key, operation) ? 0 : -1;
        }
        if (action is Forward or Backward)
        {
            if (node.Range is { ReadOnly: false } range)
            {
                double step = range.Step > 0 ? range.Step : (range.Maximum - range.Minimum) / 10;
                double value = Math.Clamp(range.Value + (action == Forward ? step : -step), range.Minimum, range.Maximum);
                return host.Post(key, AccessibilityAction.SetRangeValue, value) ? 0 : -1;
            }
            return host.Post(key, AccessibilityAction.ScrollIntoView) ? 0 : -1;
        }
        if (action == EditText && arguments != 0 &&
            (GetArgument(arguments, "setText", out nint valuePointer) == 0 || GetArgument(arguments, "text", out valuePointer) == 0))
            return host.Post(key, AccessibilityAction.SetText, text: Marshal.PtrToStringUTF8(valuePointer)) ? 0 : -1;
        return -1;
    });

    private void Describe(nint info, AccessibilityNode node, int inputFocus)
    {
        SetId(info, node.Id);
        SetParent(info, node.Parent == 0 ? -1 : node.Parent);
        SetType(info, node.Info.Role switch
        {
            AccessibilityRole.Button => "button",
            AccessibilityRole.Toggle => "checkbox",
            AccessibilityRole.TextInput => "textInput",
            AccessibilityRole.Slider => "slider",
            AccessibilityRole.ProgressBar => "progress",
            AccessibilityRole.Text or AccessibilityRole.Link => "text",
            AccessibilityRole.Item => "list",
            _ => "group"
        });
        SetLabel(info, node.Info.Name ?? "");
        SetDescription(info, node.Info.Description ?? "");
        SetText(info, node.Info.Password ? "" : node.Info.Value ?? node.Info.Name ?? "");
        if (node.Children.Length != 0)
        {
            long[] children = Array.ConvertAll(node.Children, static id => (long)id);
            fixed (long* pointer = children) SetChildren(info, children.Length, pointer);
        }
        Rect rect = node.VisibleBounds.IsEmpty() ? node.Bounds : node.VisibleBounds;
        var bounds = new NativeRect(rect.X + Volatile.Read(ref x), rect.Y + Volatile.Read(ref y), 0, 0);
        bounds.Right = bounds.Left + rect.Width;
        bounds.Bottom = bounds.Top + rect.Height;
        SetBounds(info, ref bounds);
        SetVisible(info, Bool(!node.VisibleBounds.IsEmpty()));
        SetEnabled(info, Bool(node.Enabled));
        SetFocused(info, Bool(inputFocus == node.Id));
        SetAccessibilityFocused(info, Bool(focused == node.Id));
        SetCheckable(info, Bool(node.Info.Checked != null));
        SetChecked(info, Bool(node.Info.Checked == true));
        SetIsPassword(info, Bool(node.Info.Password));
        bool editable = node.Actions.HasFlag(AccessibilityAction.SetText);
        SetEditable(info, Bool(editable));
        bool clickable = node.Actions.HasFlag(AccessibilityAction.Invoke) || node.Actions.HasFlag(AccessibilityAction.Toggle) ||
            node.Info.Role == AccessibilityRole.TextInput && node.Focusable;
        SetClickable(info, Bool(clickable));
        SetFocusable(info, Bool(node.Focusable || node.Info.Role == AccessibilityRole.Text || !string.IsNullOrWhiteSpace(node.Info.Name)));
        Operation* operations = stackalloc Operation[6];
        nint description = (nint)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(EmptyActionDescription));
        int count = 0;
        operations[count++] = new(focused == node.Id ? ClearFocus : GainFocus, description);
        if (clickable) operations[count++] = new(Click, description);
        if (editable) operations[count++] = new(EditText, description);
        if (node.Range is { } range)
        {
            Range data = new(range.Minimum, range.Maximum, range.Value);
            SetRange(info, ref data);
        }
        if (node.Range is { ReadOnly: false } || node.Actions.HasFlag(AccessibilityAction.ScrollIntoView))
        {
            SetScrollable(info, 1);
            operations[count++] = new(Forward, description);
            operations[count++] = new(Backward, description);
        }
        SetActions(info, count, operations);
    }

    private void Notify(int type, AccessibilityNode node, int inputFocus)
    {
        nint info = CreateElement(), notification = CreateEvent();
        try
        {
            if (info == 0 || notification == 0) return;
            Describe(info, node, inputFocus);
            SetEventType(notification, type);
            SetEventElement(notification, info);
            SendEvent(provider, notification, &Completed);
        }
        finally
        {
            if (notification != 0) DestroyEvent(notification);
            if (info != 0) DestroyElement(info);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Completed(int result) { }

    private static byte Bool(bool value) => value ? (byte)1 : (byte)0;
    private static int Id(long id) => id <= 0 ? AccessibilityTree.RootId : id <= int.MaxValue ? (int)id : -1;
    private int Guard(Func<int> action)
    {
        if (disposed) return -1;
        try { return action(); }
        catch (Exception) { return -1; }
    }

    public void Dispose()
    {
        disposed = true;
        host.Dispose();
        // The native provider owns the callback table until the XComponent is destroyed.
        GC.KeepAlive(callbacks);
    }

    [LibraryImport(AceLibrary, EntryPoint = "OH_NativeXComponent_GetNativeAccessibilityProvider")]
    private static partial int GetProvider(OH_NativeXComponent* component, out nint provider);
    [LibraryImport(AceLibrary, EntryPoint = "OH_NativeXComponent_GetXComponentOffset")]
    private static partial int GetOffset(OH_NativeXComponent* component, nint window, out double x, out double y);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityProviderRegisterCallback")]
    private static partial int Register(nint provider, ref Callbacks callbacks);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AddAndGetAccessibilityElementInfo")]
    private static partial nint AddElement(nint list);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetElementId")]
    private static partial int SetId(nint info, int id);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetParentId")]
    private static partial int SetParent(nint info, int id);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetComponentType", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetType(nint info, string type);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetContents", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetText(nint info, string text);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetAccessibilityText", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetLabel(nint info, string name);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetAccessibilityDescription", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetDescription(nint info, string description);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetChildNodeIds")]
    private static partial int SetChildren(nint info, int count, long* children);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetOperationActions")]
    private static partial int SetActions(nint info, int count, Operation* actions);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetScreenRect")]
    private static partial int SetBounds(nint info, ref NativeRect bounds);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetEnabled")]
    private static partial int SetEnabled(nint info, byte value);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetVisible")]
    private static partial int SetVisible(nint info, byte value);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetFocusable")]
    private static partial int SetFocusable(nint info, byte value);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetFocused")]
    private static partial int SetFocused(nint info, byte value);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetAccessibilityFocused")]
    private static partial int SetAccessibilityFocused(nint info, byte value);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetCheckable")]
    private static partial int SetCheckable(nint info, byte value);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetChecked")]
    private static partial int SetChecked(nint info, byte value);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetClickable")]
    private static partial int SetClickable(nint info, byte value);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetEditable")]
    private static partial int SetEditable(nint info, byte value);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetIsPassword")]
    private static partial int SetIsPassword(nint info, byte value);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetScrollable")]
    private static partial int SetScrollable(nint info, byte value);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityElementInfoSetRangeInfo")]
    private static partial int SetRange(nint info, ref Range range);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_FindAccessibilityActionArgumentByKey", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int GetArgument(nint arguments, string key, out nint value);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_CreateAccessibilityElementInfo")]
    private static partial nint CreateElement();
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_DestoryAccessibilityElementInfo")]
    private static partial void DestroyElement(nint info);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_CreateAccessibilityEventInfo")]
    private static partial nint CreateEvent();
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_DestoryAccessibilityEventInfo")]
    private static partial void DestroyEvent(nint info);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityEventSetEventType")]
    private static partial int SetEventType(nint info, int type);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_AccessibilityEventSetElementInfo")]
    private static partial int SetEventElement(nint info, nint element);
    [LibraryImport(AceLibrary, EntryPoint = "OH_ArkUI_SendAccessibilityAsyncEvent")]
    private static partial void SendEvent(nint provider, nint info, delegate* unmanaged[Cdecl]<int, void> completed);
}
