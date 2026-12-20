#nullable enable annotations
using WindEngine.App.Storage;
using System.Globalization;

namespace WindEngine.Platforms.Web
{
    public sealed class BrowserRegistry : IRegistry
    {
        private readonly IBrowserBridge bridge;
        public BrowserRegistry(IBrowserBridge bridge) => this.bridge = bridge;
        public bool? GetBool(string name) => bool.TryParse(GetString(name), out bool value) ? value : null;
        public int? GetInt(string name) => int.TryParse(GetString(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : null;
        public double? GetDouble(string name) => double.TryParse(GetString(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : null;
        public string? GetString(string name) => this.bridge.ReadSetting(name);
        public void SetBool(string name, bool value) => SetString(name, value.ToString());
        public void SetInt(string name, int value) => SetString(name, value.ToString(CultureInfo.InvariantCulture));
        public void SetDouble(string name, double value) => SetString(name, value.ToString("R", CultureInfo.InvariantCulture));
        public void SetString(string name, string value) => this.bridge.WriteSetting(name, value);
        public bool Flush() => true;
    }
}
