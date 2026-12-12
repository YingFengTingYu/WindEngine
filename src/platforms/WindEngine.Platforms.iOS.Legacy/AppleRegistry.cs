using WindEngine.App.Storage;
using WindEngine;
using System.Runtime.InteropServices;
using System.Threading;

namespace WindEngine.Platforms.iOS.Legacy
{
    internal sealed class AppleRegistry : IRegistry
    {
        private readonly Lock registryLock = new Lock();
        public string? GetString(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            lock (registryLock)
            {
                nint value = WindLegacy_PreferencesCopyString(name);
                try
                {
                    return Marshal.PtrToStringUTF8(value);
                }
                finally
                {
                    WindLegacy_PreferencesFreeString(value);
                }
            }
        }

        public void SetString(string name, string value)
        {
            ArgumentNullException.ThrowIfNull(name);
            lock (registryLock)
            {
                WindLegacy_PreferencesSetString(name, value ?? "");
            }
        }

        public bool? GetBool(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            lock (registryLock)
            {
                return WindLegacy_PreferencesGetBool(name, out int value) != 0 ? value != 0 : null;
            }
        }

        public int? GetInt(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            lock (registryLock)
            {
                return WindLegacy_PreferencesGetInt(name, out int value) != 0 ? value : null;
            }
        }

        public double? GetDouble(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            lock (registryLock)
            {
                return WindLegacy_PreferencesGetDouble(name, out double value) != 0 ? value : null;
            }
        }

        public void SetBool(string name, bool value)
        {
            ArgumentNullException.ThrowIfNull(name);
            lock (registryLock)
            {
                WindLegacy_PreferencesSetBool(name, value ? 1 : 0);
            }
        }

        public void SetInt(string name, int value)
        {
            ArgumentNullException.ThrowIfNull(name);
            lock (registryLock)
            {
                WindLegacy_PreferencesSetInt(name, value);
            }
        }

        public void SetDouble(string name, double value)
        {
            ArgumentNullException.ThrowIfNull(name);
            lock (registryLock)
            {
                WindLegacy_PreferencesSetDouble(name, value);
            }
        }

        [DllImport("__Internal")]
        private static extern nint WindLegacy_PreferencesCopyString([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        [DllImport("__Internal")]
        private static extern void WindLegacy_PreferencesFreeString(nint value);
        [DllImport("__Internal")]
        private static extern void WindLegacy_PreferencesSetString([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
        [DllImport("__Internal")]
        private static extern int WindLegacy_PreferencesGetBool([MarshalAs(UnmanagedType.LPUTF8Str)] string name, out int value);
        [DllImport("__Internal")]
        private static extern int WindLegacy_PreferencesGetInt([MarshalAs(UnmanagedType.LPUTF8Str)] string name, out int value);
        [DllImport("__Internal")]
        private static extern int WindLegacy_PreferencesGetDouble([MarshalAs(UnmanagedType.LPUTF8Str)] string name, out double value);
        [DllImport("__Internal")]
        private static extern void WindLegacy_PreferencesSetBool([MarshalAs(UnmanagedType.LPUTF8Str)] string name, int value);
        [DllImport("__Internal")]
        private static extern void WindLegacy_PreferencesSetInt([MarshalAs(UnmanagedType.LPUTF8Str)] string name, int value);
        [DllImport("__Internal")]
        private static extern void WindLegacy_PreferencesSetDouble([MarshalAs(UnmanagedType.LPUTF8Str)] string name, double value);
    }
}
