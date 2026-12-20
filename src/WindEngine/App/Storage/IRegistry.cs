#nullable enable annotations
namespace WindEngine.App.Storage
{
    /// <summary>Small, typed preferences. A missing key or a different value type reads as null.</summary>
    public interface IRegistry
    {
        void SetBool(string name, bool value);
        bool? GetBool(string name);
        void SetInt(string name, int value);
        int? GetInt(string name);
        void SetDouble(string name, double value);
        double? GetDouble(string name);
        void SetString(string name, string value);
        string? GetString(string name);

        /// <summary>Submit pending changes to the backing store. Some platforms persist them asynchronously.</summary>
        bool Flush()
        {
            return true;
        }
    }
}
