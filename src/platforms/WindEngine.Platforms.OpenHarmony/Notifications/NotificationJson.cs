using System.Text.Json.Nodes;

namespace WindEngine.Platforms.OpenHarmony;

internal static class NotificationJson
{
    internal static string Serialize(IReadOnlyList<LocalNotification> items)
    {
        var array = new JsonArray();
        foreach (var item in items)
            array.Add((JsonNode)new JsonObject
            {
                ["id"] = item.Id, ["due"] = item.Due.ToUnixTimeMilliseconds(),
                ["title"] = item.Title, ["body"] = item.Body, ["payload"] = item.Payload
            });
        return array.ToJsonString();
    }
}
