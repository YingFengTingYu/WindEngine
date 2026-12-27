using WindEngine.App;
using System.Buffers;
using System.Text;
using System.Text.Json;

namespace WindEngine.Platforms.BilibiliToy;

internal sealed class BrowserAccessibility(Application app, IBrowserBridge bridge) : IDisposable
{
    private readonly UiAccessibilityHost host = new(app);

    internal void Update(int width, int height, bool active)
    {
        if (!host.Update(width, height, true, active)) return;
        AccessibilityTree tree = host.Snapshot;
        ArrayBufferWriter<byte> buffer = new();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartArray();
            Write(tree.Nodes[AccessibilityTree.RootId]);
            json.WriteEndArray();

            void Write(AccessibilityNode node)
            {
                json.WriteStartObject();
                json.WriteNumber("id", node.Id);
                json.WriteNumber("parent", node.Parent);
                json.WriteString("role", node.Info.Role.ToString());
                json.WriteString("name", node.Info.Name);
                json.WriteString("description", node.Info.Description);
                json.WriteString("value", node.Info.Value);
                if (node.Info.Checked is bool selected) json.WriteBoolean("checked", selected);
                json.WriteBoolean("password", node.Info.Password);
                json.WriteBoolean("readOnly", !node.Actions.HasFlag(AccessibilityAction.SetText));
                json.WriteBoolean("enabled", node.Enabled);
                json.WriteBoolean("focusable", node.Focusable);
                json.WriteBoolean("invoke", node.Actions.HasFlag(AccessibilityAction.Invoke));
                json.WriteBoolean("toggle", node.Actions.HasFlag(AccessibilityAction.Toggle));
                if (node.Range is { } range && double.IsFinite(range.Value) &&
                    double.IsFinite(range.Minimum) && double.IsFinite(range.Maximum))
                {
                    json.WriteNumber("number", range.Value);
                    json.WriteNumber("min", range.Minimum);
                    json.WriteNumber("max", range.Maximum);
                    if (double.IsFinite(range.Step)) json.WriteNumber("step", range.Step);
                }
                json.WriteEndObject();
                foreach (int child in node.Children) Write(tree.Nodes[child]);
            }
        }
        bridge.PublishAccessibility(Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    internal bool Perform(int id, string action, double value, string text) => host.Post(id, action switch
    {
        "focus" => AccessibilityAction.Focus,
        "invoke" => AccessibilityAction.Invoke,
        "toggle" => AccessibilityAction.Toggle,
        "range" => AccessibilityAction.SetRangeValue,
        "text" => AccessibilityAction.SetText,
        "scroll" => AccessibilityAction.ScrollIntoView,
        _ => AccessibilityAction.None
    }, value, text);

    public void Dispose() => host.Dispose();
}
