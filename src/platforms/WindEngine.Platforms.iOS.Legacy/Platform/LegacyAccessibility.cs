using WindEngine.App;
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace WindEngine.Platforms.iOS.Legacy;

internal sealed unsafe class LegacyAccessibility : IDisposable
{
    private readonly UiAccessibilityHost host;
    private GCHandle handle;

    internal LegacyAccessibility(Application app)
    {
        host = new(app);
        handle = GCHandle.Alloc(this);
    }

    internal void Update(int width, int height, bool active)
    {
        if (!host.Update(width, height, true, active)) return;
        var tree = host.Snapshot;
        ArrayBufferWriter<byte> buffer = new();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartArray();
            Write(AccessibilityTree.RootId);
            json.WriteEndArray();

            void Write(int id)
            {
                AccessibilityNode node = tree.Nodes[id];
                if (id != AccessibilityTree.RootId && (node.Info.Role != AccessibilityRole.None ||
                    !string.IsNullOrWhiteSpace(node.Info.Name) || node.Actions.HasFlag(AccessibilityAction.Invoke)))
                {
                    Rect bounds = node.VisibleBounds.IsEmpty() ? node.Bounds : node.VisibleBounds;
                    json.WriteStartObject();
                    json.WriteNumber("id", id);
                    json.WriteNumber("actions", (int)node.Actions);
                    json.WriteString("role", node.Info.Role.ToString());
                    json.WriteString("name", node.Info.Name);
                    json.WriteString("hint", node.Info.Description);
                    json.WriteString("value", node.Info.Password ? null : node.Info.Value);
                    json.WriteBoolean("enabled", node.Enabled);
                    json.WriteBoolean("checked", node.Info.Checked == true);
                    json.WriteNumber("x", (double)bounds.X / width);
                    json.WriteNumber("y", (double)bounds.Y / height);
                    json.WriteNumber("w", (double)bounds.Width / width);
                    json.WriteNumber("h", (double)bounds.Height / height);
                    if (node.Range is { ReadOnly: false } range && double.IsFinite(range.Value) &&
                        double.IsFinite(range.Minimum) && double.IsFinite(range.Maximum))
                    {
                        json.WriteNumber("number", range.Value);
                        json.WriteNumber("min", range.Minimum);
                        json.WriteNumber("max", range.Maximum);
                        json.WriteNumber("step", double.IsFinite(range.Step) ? range.Step : 0);
                    }
                    json.WriteEndObject();
                }
                foreach (int child in node.Children) Write(child);
            }
        }
        fixed (byte* data = buffer.WrittenSpan)
            WindLegacy_SetAccessibility(data, buffer.WrittenCount, GCHandle.ToIntPtr(handle), &Perform);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Perform(nint context, int id, int action, double value)
    {
        try
        {
            var instance = (LegacyAccessibility?)GCHandle.FromIntPtr(context).Target;
            return instance?.host.Post(id, (AccessibilityAction)action, value) == true ? 1 : 0;
        }
        catch (Exception) { return 0; }
    }

    public void Dispose()
    {
        if (!handle.IsAllocated) return;
        WindLegacy_SetAccessibility(null, 0, 0, null);
        host.Dispose();
        handle.Free();
    }

    [DllImport("__Internal")]
    private static extern void WindLegacy_SetAccessibility(byte* data, int length, nint context,
        delegate* unmanaged[Cdecl]<nint, int, int, double, int> perform);
}
