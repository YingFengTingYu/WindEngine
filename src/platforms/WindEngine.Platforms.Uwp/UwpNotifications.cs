using WindEngine.App.Services;
using System.Xml.Linq;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace WindEngine.Platforms.Uwp;

internal static class UwpNotifications
{
    internal const string Prefix = "wind-local:";
    private const string Group = "wind-local";
    internal static SystemNotifications Create() => new(NotificationDelivery.SystemScheduled,
        () => Task.FromResult(ToastNotificationManager.CreateToastNotifier().Setting == NotificationSetting.Enabled),
        items =>
        {
            var notifier = ToastNotificationManager.CreateToastNotifier();
            void Clear()
            {
                foreach (var item in notifier.GetScheduledToastNotifications())
                    if (item.Group == Group) notifier.RemoveFromSchedule(item);
            }
            Clear();
            ToastNotificationManager.History.RemoveGroup(Group);
            if (items.Count != 0 && notifier.Setting != NotificationSetting.Enabled) return Task.FromResult(false);
            try
            {
                foreach (var item in items)
                {
                    if (item.Due <= DateTimeOffset.UtcNow) continue;
                    var xml = new XmlDocument();
                    xml.LoadXml(new XElement("toast",new XAttribute("launch",Prefix+item.Payload),
                        new XElement("visual",new XElement("binding",new XAttribute("template","ToastGeneric"),
                            new XElement("text",item.Title),new XElement("text",item.Body)))).ToString());
                    notifier.AddToSchedule(new ScheduledToastNotification(xml,item.Due) { Group=Group });
                }
            }
            catch { Clear(); throw; }
            return Task.FromResult(true);
        });
}
