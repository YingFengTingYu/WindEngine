using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace WindEngine
{
    public interface IAccessibilitySpeechVoice : IDisposable
    {
        AccessibilityOutputState State => AccessibilityOutputState.Ready;

        bool IsSpeaking { get; }

        bool NeedsUpdate => false;

        void Update()
        {
        }

        void Configure(AccessibilitySpeechSettings settings);
        void Speak(string text, bool interrupt);
        void Stop();
    }

    /// <summary>原生平台共用的有界语音队列；平台对象由输出线程拥有或调度到宿主线程。</summary>
    public class ThreadedAccessibilityOutput : IAccessibilityOutput
    {
        private const int MaximumPendingCommands = 16;
        private readonly object gate = new();
        private readonly Queue<SpeechCommand> commands = new();
        private readonly Thread worker;
        private readonly Func<IAccessibilitySpeechVoice> createVoice;
        private AccessibilitySpeechSettings settings = new("", 80, 0);
        private bool closing;
        private long nextCommand;
        private int state = (int)AccessibilityOutputState.Starting;
        public ThreadedAccessibilityOutput(Func<IAccessibilitySpeechVoice> createVoice)
        {
            this.createVoice = createVoice ?? throw new ArgumentNullException(nameof(createVoice));
            this.worker = new Thread(Run)
            {
                IsBackground = true,
                Name = "Accessibility speech"
            };
            this.worker.Start();
        }

        public AccessibilityOutputState State => (AccessibilityOutputState)Volatile.Read(ref this.state);

        public void Configure(AccessibilitySpeechSettings value)
        {
            lock (this.gate)
            {
                if (this.closing)
                {
                    return;
                }

                if (this.settings.VoiceId != value.VoiceId)
                {
                    this.commands.Clear();
                    Enqueue(new(null, false, true));
                }

                this.settings = value with
                {
                    Volume = Math.Clamp(value.Volume, 0, 100),
                    Rate = Math.Clamp(value.Rate, -10, 10)
                };
                Enqueue(new(null, false, false));
            }
        }

        public void Speak(string text, bool interrupt)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            lock (this.gate)
            {
                if (this.closing || State == AccessibilityOutputState.Unavailable)
                {
                    return;
                }

                if (interrupt)
                {
                    this.commands.Clear();
                }

                Enqueue(new(text.Length > 2400 ? text.Substring(0, 2400) : text, interrupt, false));
            }
        }

        public void Stop()
        {
            lock (this.gate)
            {
                if (this.closing)
                {
                    return;
                }

                this.commands.Clear();
                Enqueue(new(null, false, true));
            }
        }

        public void Dispose()
        {
            lock (this.gate)
            {
                if (this.closing)
                {
                    return;
                }

                this.closing = true;
                this.commands.Clear();
                Volatile.Write(ref this.state, (int)AccessibilityOutputState.Unavailable);
                Monitor.PulseAll(this.gate);
            }

            // 后端异常卡住时不阻塞游戏退出；线程持有后端并负责最终释放。
            if (Thread.CurrentThread != this.worker)
            {
                this.worker.Join(250);
            }
        }

        private void Enqueue(SpeechCommand command)
        {
            if (this.commands.Count >= MaximumPendingCommands)
            {
                this.commands.Dequeue();
            }

            this.commands.Enqueue(command with { Sequence = ++this.nextCommand });
            Monitor.PulseAll(this.gate);
        }

        private void Run()
        {
            IAccessibilitySpeechVoice voice = null;
            try
            {
                voice = this.createVoice() ?? throw new InvalidOperationException("No platform speech voice.");
                long started = Stopwatch.GetTimestamp();
                while (voice.State == AccessibilityOutputState.Starting)
                {
                    lock (this.gate)
                    {
                        if (this.closing)
                        {
                            break;
                        }

                        Monitor.Wait(this.gate, 40);
                    }

                    if (Stopwatch.GetElapsedTime(started) > TimeSpan.FromSeconds(30))
                    {
                        throw new TimeoutException("Speech initialization timed out.");
                    }

                    voice.Update();
                }

                lock (this.gate)
                {
                    if (!this.closing && voice.State != AccessibilityOutputState.Ready)
                    {
                        throw new InvalidOperationException("Platform speech is unavailable.");
                    }
                }

                lock (this.gate)
                {
                    if (!this.closing)
                    {
                        Volatile.Write(ref this.state, (int)AccessibilityOutputState.Ready);
                    }
                }

                while (true)
                {
                    bool update;
                    lock (this.gate)
                    {
                        if (this.closing)
                        {
                            break;
                        }

                        update = this.commands.Count == 0 || !this.commands.Peek().Stop && !this.commands.Peek().Interrupt;
                    }

                    if (update)
                    {
                        voice.Update();
                    }

                    if (voice.State == AccessibilityOutputState.Unavailable)
                    {
                        throw new InvalidOperationException("Platform speech became unavailable.");
                    }

                    SpeechCommand command;
                    AccessibilitySpeechSettings preferences;
                    lock (this.gate)
                    {
                        if (!this.closing && this.commands.Count == 0)
                        {
                            Monitor.Wait(this.gate, voice.NeedsUpdate ? 40 : Timeout.Infinite);
                        }

                        if (this.closing)
                        {
                            break;
                        }

                        if (this.commands.Count == 0)
                        {
                            continue;
                        }

                        command = this.commands.Peek();
                        preferences = this.settings;
                    }

                    // 等平台上一段播放结束再提交普通消息，保留打断和停止的响应能力。
                    if (command.Text != null && !command.Interrupt && voice.IsSpeaking)
                    {
                        lock (this.gate)
                        {
                            if (!this.closing && this.commands.Count > 0 && this.commands.Peek() == command)
                            {
                                Monitor.Wait(this.gate, 40);
                            }
                        }

                        continue;
                    }

                    lock (this.gate)
                    {
                        if (this.closing)
                        {
                            break;
                        }

                        if (this.commands.Count == 0 || this.commands.Peek() != command)
                        {
                            continue;
                        }

                        this.commands.Dequeue();
                    }

                    if (command.Stop)
                    {
                        voice.Stop();
                        continue;
                    }

                    voice.Configure(preferences);
                    if (command.Text != null)
                    {
                        voice.Speak(command.Text, command.Interrupt);
                    }
                }
            }
            catch (Exception exception)
            {
                WindEngine.Debug.OutputDebug<string>($"Accessibility speech: {exception.GetType().Name} (0x{exception.HResult:X8})");
            }
            finally
            {
                lock (this.gate)
                {
                    this.closing = true;
                    this.commands.Clear();
                    Volatile.Write(ref this.state, (int)AccessibilityOutputState.Unavailable);
                }

                try
                {
                    voice?.Stop();
                }
                catch (Exception)
                {
                }

                try
                {
                    voice?.Dispose();
                }
                catch (Exception)
                {
                }
            }
        }

        private readonly record struct SpeechCommand(string Text, bool Interrupt, bool Stop, long Sequence = 0);
    }
}
