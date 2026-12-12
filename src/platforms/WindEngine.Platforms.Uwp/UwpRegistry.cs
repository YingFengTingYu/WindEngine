using WindEngine.App.Storage;
using WindEngine;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Popups;

namespace WindEngine.Platforms.Uwp
{
    public sealed class UwpRegistry(ApplicationDataContainer settings) : IRegistry
    {
        private T? GetValue<T>(string name)
            where T : struct => settings.Values.TryGetValue(name, out object? value) && value is T typed ? typed : null;
        public bool? GetBool(string name) => GetValue<bool>(name);
        public int? GetInt(string name) => GetValue<int>(name);
        public double? GetDouble(string name) => GetValue<double>(name);
        public string GetString(string name) => settings.Values.TryGetValue(name, out object? value) && value is string text ? text : null!;
        public void SetBool(string name, bool value) => settings.Values[name] = value;
        public void SetInt(string name, int value) => settings.Values[name] = value;
        public void SetDouble(string name, double value) => settings.Values[name] = value;
        public void SetString(string name, string value) => settings.Values[name] = value;
    }
}
