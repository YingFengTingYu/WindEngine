using WindEngine.App.Services;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Xml.Linq;

namespace WindEngine.Hosts.SDL3.Notifications
{
    [SupportedOSPlatform("windows")]
    internal sealed unsafe partial class WindowsToastNotifications
    {
        // All WinRT calls are late-bound. The Win32 player can start without combase.dll or a Windows SDK projection.
        private static readonly Lazy<Api> runtime = new(() => new Api());
        private const string Manager = "Windows.UI.Notifications.ToastNotificationManager";
        private readonly string id, scheme, name;
        private readonly IReadOnlyList<string> arguments;
        internal WindowsToastNotifications(string title, string scope, IReadOnlyList<string> launchArguments)
        {
            id = "WindEngine." + scope;
            scheme = "wind-notify-" + scope.ToLowerInvariant();
            name = title;
            arguments = launchArguments;
        }

        internal bool Replace(IReadOnlyList<LocalNotification> items)
        {
            const string classes = @"Software\Classes\";
            string appKey = classes + @"AppUserModelId\" + id;
            if (items.Count == 0)
            {
                using var existing = Registry.CurrentUser.OpenSubKey(appKey);
                if (existing == null)
                {
                    return true;
                }
            }
            var api = runtime.Value;
            int initialized = api.Initialize(1);
            if (initialized < 0 && initialized != unchecked((int)0x80010106))
            {
                Marshal.ThrowExceptionForHR(initialized);
            }

            try
            {
                using var app = api.String(id);
                using var factory = api.Factory(Manager, "50ac103f-d235-4598-bbef-98fe4d1a3ad4");
                if (items.Count != 0)
                {
                    Register(classes, appKey);
                }

                using var notifier = factory.Get(7, app.Value); // IToastNotificationManagerStatics.CreateToastNotifierWithId
                using var historyFactory = api.Factory(Manager, "7ab93c52-0e48-4750-ba9d-1a4113981847");
                using var history = historyFactory.Get(6);
                ClearSchedule(notifier);
                history.Call(12, app.Value); // IToastNotificationHistory.ClearWithId (identity is private to this profile)
                if (items.Count == 0)
                {
                    return true;
                }

                using var registration = Registry.CurrentUser.OpenSubKey(appKey, true);
                if (registration.GetValue("Initialized") is not 1)
                {
                    using var doc = api.Document(new XElement("toast", new XElement("visual", new XElement("binding",
                        new XAttribute("template", "ToastGeneric"), new XElement("text", name))), new XElement("audio", new XAttribute("silent", "true"))));
                    using var toastFactory = api.Factory("Windows.UI.Notifications.ToastNotification", "04124b20-82c6-4229-b109-fd9ed4662b53");
                    using var toast = toastFactory.Get(6, doc.Value);
                    using var options = toast.As("9dfb9fd1-143a-490e-90bf-b9fba7132de7");
                    Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, byte, int>)options.Slot(10))(options.Value, 1));
                    notifier.Call(6, toast.Value);
                    history.Call(12, app.Value);
                    registration.SetValue("Initialized", 1);
                }
                int setting;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int*, int>)notifier.Slot(8))(notifier.Value, &setting));
                if (setting != 0)
                {
                    return false;
                }

                using var scheduledFactory = api.Factory("Windows.UI.Notifications.ScheduledToastNotification", "e7bed191-0bb9-4189-8394-31761b476fd7");
                try
                {
                    foreach (var item in items)
                    {
                        if (item.Due <= DateTimeOffset.UtcNow)
                        {
                            continue;
                        }

                        var launch = scheme + "://open/" + Uri.EscapeDataString(item.Payload);
                        using var doc = api.Document(new XElement("toast", new XAttribute("activationType", "protocol"), new XAttribute("launch", launch),
                            new XElement("visual", new XElement("binding", new XAttribute("template", "ToastGeneric"),
                                new XElement("text", item.Title), new XElement("text", item.Body)))));
                        nint value;
                        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, long, nint*, int>)scheduledFactory.Slot(6))(
                            scheduledFactory.Value, doc.Value, item.Due.ToFileTime(), &value));
                        using var scheduled = new Com(value);
                        notifier.Call(9, scheduled.Value);
                    }
                }
                catch { ClearSchedule(notifier); throw; }
                return true;
            }
            finally
            {
                if (initialized >= 0)
                {
                    api.Uninitialize();
                }
            }
        }

        private static void ClearSchedule(Com notifier)
        {
            using var list = notifier.Get(11); // IVectorView<ScheduledToastNotification>
            uint count;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, uint*, int>)list.Slot(7))(list.Value, &count));
            for (uint i = 0; i < count; i++)
            {
                nint item;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)list.Slot(6))(list.Value, i, &item));
                using var scheduled = new Com(item);
                notifier.Call(10, scheduled.Value);
            }
        }

        private void Register(string classes, string appKey)
        {
            using var app = Registry.CurrentUser.CreateSubKey(appKey);
            app.SetValue("DisplayName", name);
            app.SetValue("CustomActivator", Guid.ParseExact(id["WindEngine.".Length..], "N").ToString("B"));
            app.SetValue("ShowInSettings", 1);
            string executable = Environment.ProcessPath ?? throw new IOException("Missing executable path.");
            var args = new List<string> { executable };
            if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            {
                args.Add(Path.GetFullPath(Environment.GetCommandLineArgs()[0]));
            }

            args.AddRange(arguments);
            args.Add("--wind-notification");
            using var protocol = Registry.CurrentUser.CreateSubKey(classes + scheme);
            protocol.SetValue("", "URL:" + name);
            protocol.SetValue("URL Protocol", "");
            using var command = protocol.CreateSubKey(@"shell\open\command");
            command.SetValue("", string.Join(" ", args.Select(Quote)) + " \"%1\"");
        }

        private static string Quote(string arg)
        {
            // CommandLineToArgvW doubles a run of backslashes before a closing quote.
            if (arg.Contains('"') || arg.Contains('%') || arg.Contains('\0'))
            {
                throw new ArgumentException("Invalid protocol launch argument.");
            }

            return "\"" + arg + new string('\\', arg.Length - arg.TrimEnd('\\').Length) + "\"";
        }

        private sealed class Com(nint value) : IDisposable
        {
            internal nint Value => value;
            internal nint Slot(int i) => (*(nint**)value)[i];
            public void Dispose() => ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(2))(value);
            internal Com As(string iid)
            {
                Guid guid = new(iid); nint result;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(0))(value, &guid, &result));
                return new(result);
            }
            internal Com Get(int slot)
            {
                nint result;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(slot))(value, &result));
                return new(result);
            }
            internal Com Get(int slot, nint arg)
            {
                nint result;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(slot))(value, arg, &result));
                return new(result);
            }
            internal void Call(int slot, nint argument) =>
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(slot))(value, argument));
        }

        private sealed class HString(nint value, Api api) : IDisposable
        {
            internal nint Value => value;
            public void Dispose() => api.DeleteString(value);
        }

        private sealed class Api
        {
            private readonly nint module = NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, "combase.dll"));
            internal readonly delegate* unmanaged[Stdcall]<uint, int> Initialize;
            internal readonly delegate* unmanaged[Stdcall]<void> Uninitialize;
            internal readonly delegate* unmanaged[Stdcall]<nint, int> DeleteString;
            private readonly delegate* unmanaged[Stdcall]<char*, uint, nint*, int> createString;
            private readonly delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int> getFactory;
            private readonly delegate* unmanaged[Stdcall]<nint, nint*, int> activate;
            internal Api()
            {
                Initialize = (delegate* unmanaged[Stdcall]<uint, int>)NativeLibrary.GetExport(module, "RoInitialize");
                Uninitialize = (delegate* unmanaged[Stdcall]<void>)NativeLibrary.GetExport(module, "RoUninitialize");
                DeleteString = (delegate* unmanaged[Stdcall]<nint, int>)NativeLibrary.GetExport(module, "WindowsDeleteString");
                createString = (delegate* unmanaged[Stdcall]<char*, uint, nint*, int>)NativeLibrary.GetExport(module, "WindowsCreateString");
                getFactory = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)NativeLibrary.GetExport(module, "RoGetActivationFactory");
                activate = (delegate* unmanaged[Stdcall]<nint, nint*, int>)NativeLibrary.GetExport(module, "RoActivateInstance");
            }
            internal HString String(string s)
            {
                nint value;
                fixed (char* p = s) Marshal.ThrowExceptionForHR(createString(p, (uint)s.Length, &value));
                return new(value, this);
            }
            internal Com Factory(string name, string iid)
            {
                using var type = String(name);
                Guid guid = new(iid); nint result;
                Marshal.ThrowExceptionForHR(getFactory(type.Value, &guid, &result));
                return new(result);
            }
            internal Com Document(XElement xml)
            {
                using var type = String("Windows.Data.Xml.Dom.XmlDocument");
                nint result;
                Marshal.ThrowExceptionForHR(activate(type.Value, &result));
                using var instance = new Com(result);
                using var io = instance.As("6cd0e74e-ee65-4489-9ebf-ca43e87ba637");
                using var content = String(xml.ToString(SaveOptions.DisableFormatting));
                io.Call(6, content.Value);
                return instance.As("f7f3a506-1e87-42d6-bcfb-b8c809fa5494");
            }
        }
    }
}
