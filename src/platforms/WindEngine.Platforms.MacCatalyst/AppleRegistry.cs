using WindEngine.App.Storage;
namespace WindEngine.Platforms.MacCatalyst
{
    using Foundation;
    using WindEngine;
    using System.Threading;

    public sealed class AppleRegistry : IRegistry
    {
        private readonly Lock registryLock = new();
        public string? GetString(string name)
        {
            lock (registryLock)
            {
                using NSUserDefaults preference = GetUserDefaults();
                return preference.StringForKey(name);
            }
        }

        public void SetString(string name, string value)
        {
            lock (registryLock)
            {
                using NSUserDefaults preference = GetUserDefaults();
                preference.SetString(value, name);
            }
        }

        public void SetBool(string name, bool value)
        {
            lock (registryLock)
            {
                using NSUserDefaults preference = GetUserDefaults();
                preference.SetBool(value, name);
            }
        }

        public bool? GetBool(string name)
        {
            lock (registryLock)
            {
                using NSUserDefaults preference = GetUserDefaults();
                return preference[name] != null ? preference.BoolForKey(name) : null;
            }
        }

        public void SetInt(string name, int value)
        {
            lock (registryLock)
            {
                using NSUserDefaults preference = GetUserDefaults();
                preference.SetInt(value, name);
            }
        }

        public int? GetInt(string name)
        {
            lock (registryLock)
            {
                using NSUserDefaults preference = GetUserDefaults();
                return preference[name] != null ? (int)preference.IntForKey(name) : null;
            }
        }

        public void SetDouble(string name, double value)
        {
            lock (registryLock)
            {
                using NSUserDefaults preference = GetUserDefaults();
                preference.SetDouble(value, name);
            }
        }

        public double? GetDouble(string name)
        {
            lock (registryLock)
            {
                using NSUserDefaults preference = GetUserDefaults();
                return preference[name] != null ? preference.DoubleForKey(name) : null;
            }
        }

        private static NSUserDefaults GetUserDefaults()
        {
            return NSUserDefaults.StandardUserDefaults;
        }
    }
}
