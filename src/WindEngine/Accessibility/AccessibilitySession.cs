using System;

namespace WindEngine
{
    /// <summary>游戏线程上的输出生命周期与重读缓存。关闭时不创建平台服务，不保留待朗读信息。</summary>
    public sealed class AccessibilitySession : IDisposable
    {
        private readonly Func<IAccessibilityOutput> factory;
        private IAccessibilityOutput output;
        private AccessibilitySpeechSettings settings;
        private string lastText = string.Empty;
        private bool suspended;
        public AccessibilitySession(Func<IAccessibilityOutput> factory)
        {
            this.factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public AccessibilitySpeechSettings Settings => settings;
        public bool Enabled { get; private set; }
        public AccessibilityOutputState State => this.output?.State ?? AccessibilityOutputState.Unavailable;

        public void Configure(bool enabled, AccessibilitySpeechSettings preferences)
        {
            if (!enabled)
            {
                Dispose();
                return;
            }

            if (!Enabled)
            {
                Enabled = true;
                this.settings = preferences;
                try
                {
                    this.output = this.factory() ?? UnsupportedAccessibilityOutput.Instance;
                    this.output.Configure(preferences);
                }
                catch (Exception exception)
                {
                    Fail(exception);
                }
            }
            else if (this.settings != preferences)
            {
                this.settings = preferences;
                TryOutput(() => this.output?.Configure(preferences));
            }
        }

        public void Speak(string text, bool interrupt = true, bool force = false)
        {
            if (!Enabled || this.suspended || string.IsNullOrWhiteSpace(text) || !force && text == this.lastText)
            {
                return;
            }

            this.lastText = text;
            TryOutput(() => this.output?.Speak(text, interrupt));
        }

        public void Repeat()
        {
            Speak(this.lastText, force: true);
        }

        public void Stop()
        {
            TryOutput(() => this.output?.Stop());
        }

        public void Suspend(bool value)
        {
            if (this.suspended == value)
            {
                return;
            }

            this.suspended = value;
            if (value)
            {
                Stop();
            }
        }

        public void ClearContext()
        {
            Stop();
            this.lastText = string.Empty;
        }

        public void Dispose()
        {
            Enabled = false;
            this.lastText = string.Empty;
            IAccessibilityOutput previous = this.output;
            this.output = null;
            if (previous == null)
            {
                return;
            }

            try
            {
                previous.Stop();
            }
            catch (Exception exception)
            {
                Debug.OutputDebug<string>(exception.Message);
            }

            try
            {
                previous.Dispose();
            }
            catch (Exception exception)
            {
                Debug.OutputDebug<string>(exception.Message);
            }
        }

        private void TryOutput(Action action)
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
        }

        private void Fail(Exception exception)
        {
            // 只记录后端错误，不把朗读正文（可能含玩家输入）写入日志。
            Debug.OutputDebug<string>($"Accessibility output: {exception.GetType().Name}");
            IAccessibilityOutput previous = this.output;
            this.output = UnsupportedAccessibilityOutput.Instance;
            try
            {
                previous?.Dispose();
            }
            catch (Exception)
            {
            }
        }
    }
}
