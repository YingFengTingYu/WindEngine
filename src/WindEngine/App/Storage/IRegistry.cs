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
        // 尚无字符串设置的平台可以保持默认实现；提供语音选择的平台必须持久化语音标识。
        void SetString(string name, string value)
        {
        }

        string GetString(string name) => null;
        bool Flush()
        {
            return true;
        }
    }
}
