using System;

namespace WindEngine
{
    public enum AccessibilityOutputState
    {
        Unavailable,
        Starting,
        Ready
    }

    public readonly record struct AccessibilitySpeechSettings(string Language, int Volume, int Rate, string VoiceId = "");
    // Language 使用 BCP-47；多语言引擎以分号分隔。Quality 为 0 时不按音质合并。
    public readonly record struct AccessibilityVoice(string Id, string Name, string Language = "", int Quality = 0);
    /// <summary>
    /// 平台语音输出。调用不得阻塞游戏线程；实现自行调度平台线程及有限长度的语音队列。
    /// Stop 和 Dispose 必须取消待播内容，并调度平台线程停止和释放；文本是纯文本，不能作为 SSML 执行。
    /// </summary>
    public interface IAccessibilityOutput : IDisposable
    {
        AccessibilityOutputState State { get; }

        void Configure(AccessibilitySpeechSettings settings);
        void Speak(string text, bool interrupt);
        void Stop();
    }

    public sealed class UnsupportedAccessibilityOutput : IAccessibilityOutput
    {
        public static UnsupportedAccessibilityOutput Instance { get; } = new();

        private UnsupportedAccessibilityOutput()
        {
        }

        public AccessibilityOutputState State => AccessibilityOutputState.Unavailable;

        public void Configure(AccessibilitySpeechSettings settings)
        {
        }

        public void Speak(string text, bool interrupt)
        {
        }

        public void Stop()
        {
        }

        public void Dispose()
        {
        }
    }
}
