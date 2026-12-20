namespace WindEngine.App.Storage
{
    public interface IRegistry
    {
        void SetBool(string name, bool value);
        bool? GetBool(string name);
        void SetInt(string name, int value);
        int? GetInt(string name);
        void SetDouble(string name, double value);
        double? GetDouble(string name);
        void SetString(string name, string value);
#nullable enable annotations
        string? GetString(string name);
#nullable restore annotations
        bool Flush()
        {
            return true;
        }
    }
}
