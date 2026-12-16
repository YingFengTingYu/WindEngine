#if WP7_PHONE_SERVICES
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Phone.Scheduler;
using Microsoft.Xna.Framework;
using WindEngine.App.Services;

namespace WindEngine.Platforms.WP7
{
    internal static class PhoneReminders
    {
        private const string Prefix = "WindEngine.";
        private const string Parameter = "windReminder";

        // WP7 has no separate permission prompt. Scheduling is subject to the system quota.
        internal static SystemNotifications Create() => new(NotificationDelivery.SystemScheduled,
            () => Task.FromResult(true), Replace);

        private static Task<bool> Replace(IList<LocalNotification> items)
        {
            var next = new Dictionary<string, Reminder>();
            foreach (var item in items)
            {
                string token = Convert.ToBase64String(Encoding.UTF8.GetBytes(item.Payload))
                    .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                var reminder = new Reminder(Prefix + item.Id)
                {
                    Title = item.Title,
                    Content = item.Body,
                    BeginTime = item.Due.LocalDateTime,
                    RecurrenceType = RecurrenceInterval.None,
                    NavigationUri = new Uri("/?" + Parameter + "=" + token, UriKind.Relative)
                };
                next.Add(reminder.Name, reminder);
            }

            var previous = new Dictionary<string, Reminder>();
            foreach (var old in ScheduledActionService.GetActions<Reminder>())
                if (old.Name.StartsWith(Prefix, StringComparison.Ordinal)) previous.Add(old.Name, old);

            try
            {
                // Release unused slots before adding any new reminders.
                foreach (var name in previous.Keys)
                    if (!next.ContainsKey(name)) ScheduledActionService.Remove(name);
                foreach (var pair in next)
                    if (previous.ContainsKey(pair.Key)) ScheduledActionService.Replace(pair.Value);
                    else ScheduledActionService.Add(pair.Value);
                return Task.FromResult(true);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // ScheduledActionService has no transaction. Restore future reminders where possible.
                foreach (var name in next.Keys)
                    if (!previous.ContainsKey(name)) Restore(name, null);
                foreach (var pair in previous) Restore(pair.Key, pair.Value);
                return Task.FromResult(false);
            }
        }

        private static void Restore(string name, Reminder old)
        {
            try
            {
                var current = ScheduledActionService.Find(name);
                if (old == null)
                {
                    if (current is Reminder) ScheduledActionService.Remove(name);
                }
                else if (old.BeginTime > DateTime.Now)
                {
                    if (current == null) ScheduledActionService.Add(old);
                    else if (current is Reminder) ScheduledActionService.Replace(old);
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException) { }
        }

        internal static void Activate(SystemNotifications notifications, LaunchParameters parameters)
        {
            if (notifications == null || parameters == null ||
                !parameters.TryGetValue(Parameter, out string token) || token == null) return;
            parameters.Remove(Parameter);
            try
            {
                string encoded = token.Replace('-', '+').Replace('_', '/');
                byte[] data = Convert.FromBase64String(encoded.PadRight((encoded.Length + 3) / 4 * 4, '='));
                notifications.ReceiveActivation(Encoding.UTF8.GetString(data, 0, data.Length));
            }
            catch (FormatException) { }
        }
    }
}
#endif
