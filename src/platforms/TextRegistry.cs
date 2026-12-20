#nullable enable
using System.Globalization;

namespace WindEngine.App.Storage;

/// <summary>One tagged value per key for hosts whose bridge exposes only strings.</summary>
internal class TextRegistry(Func<string, string?> read, Action<string, string> write) : IRegistry
{
    public bool? GetBool(string name) => read(name) switch { "b:1" => true, "b:0" => false, _ => null };

    public int? GetInt(string name) => read(name) is string text && text.StartsWith("i:", StringComparison.Ordinal)
        && int.TryParse(text.AsSpan(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : null;

    public double? GetDouble(string name) => read(name) is string text && text.StartsWith("d:", StringComparison.Ordinal)
        && double.TryParse(text.AsSpan(2), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : null;

    public string? GetString(string name) => read(name) is string text && text.StartsWith("s:", StringComparison.Ordinal)
        ? text[2..] : null;

    public void SetBool(string name, bool value) => write(name, value ? "b:1" : "b:0");
    public void SetInt(string name, int value) => write(name, "i:" + value.ToString(CultureInfo.InvariantCulture));
    public void SetDouble(string name, double value) => write(name, "d:" + value.ToString("R", CultureInfo.InvariantCulture));
    public void SetString(string name, string value) => write(name, "s:" + value);
}
