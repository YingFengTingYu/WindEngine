using System;
using System.Threading;

namespace WindEngine
{
    /// <summary>将原生语音调用调度到宿主线程；代次隔离保证停读后不会补播旧任务。</summary>
    public abstract class MainThreadSpeechVoice : IAccessibilitySpeechVoice
    {
        private readonly Action<Action> post;
        private AccessibilitySpeechSettings settings = new("", 80, 0);
        private long generation;
        private long activeSpeech;
        private int closed;
        private int state = (int)AccessibilityOutputState.Starting;
        protected MainThreadSpeechVoice(Action<Action> post)
        {
            this.post = post ?? throw new ArgumentNullException(nameof(post));
        }

        public AccessibilityOutputState State => (AccessibilityOutputState)Volatile.Read(ref this.state);
        public bool IsSpeaking => Volatile.Read(ref this.activeSpeech) != 0;
        public bool NeedsUpdate => true;
        protected bool IsClosed => Volatile.Read(ref this.closed) != 0;

        protected void Initialize() => Dispatch(InitializeOnHost);
        protected abstract void InitializeOnHost();
        protected abstract void SpeakOnHost(string text, AccessibilitySpeechSettings settings, long requestId);
        protected abstract void StopOnHost();
        protected abstract void DisposeOnHost();
        protected void Ready()
        {
            if (!IsClosed)
            {
                Volatile.Write(ref this.state, (int)AccessibilityOutputState.Ready);
            }
        }

        protected void Unavailable()
        {
            Interlocked.Exchange(ref this.activeSpeech, 0);
            Volatile.Write(ref this.state, (int)AccessibilityOutputState.Unavailable);
        }

        protected bool IsCurrentRequest(long requestId) => !IsClosed && Volatile.Read(ref this.activeSpeech) == requestId;
        protected void Finished(long requestId)
        {
            if (!IsClosed)
            {
                Interlocked.CompareExchange(ref this.activeSpeech, 0, requestId);
            }
        }

        public void Configure(AccessibilitySpeechSettings value) => this.settings = value;
        public void Speak(string text, bool interrupt)
        {
            if (IsClosed)
            {
                return;
            }

            long requestId = Interlocked.Increment(ref this.generation);
            AccessibilitySpeechSettings preferences = this.settings;
            Interlocked.Exchange(ref this.activeSpeech, requestId);
            Dispatch(() =>
            {
                if (requestId != Volatile.Read(ref this.generation))
                {
                    return;
                }

                if (interrupt)
                {
                    StopOnHost();
                }

                SpeakOnHost(text, preferences, requestId);
            });
        }

        public void Stop()
        {
            Interlocked.Increment(ref this.generation);
            Interlocked.Exchange(ref this.activeSpeech, 0);
            Dispatch(StopOnHost);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this.closed, 1) != 0)
            {
                return;
            }

            Interlocked.Increment(ref this.generation);
            Unavailable();
            Dispatch(() =>
            {
                try
                {
                    StopOnHost();
                }
                finally
                {
                    DisposeOnHost();
                }
            }, true);
        }

        protected void Dispatch(Action action, bool allowClosed = false)
        {
            try
            {
                this.post(() =>
                {
                    if (IsClosed && !allowClosed)
                    {
                        return;
                    }

                    try
                    {
                        action();
                    }
                    catch (Exception exception)
                    {
                        Debug.OutputDebug<string>($"Accessibility host: {exception.GetType().Name}");
                        Unavailable();
                    }
                });
            }
            catch (Exception exception)
            {
                Debug.OutputDebug<string>($"Accessibility dispatch: {exception.GetType().Name}");
                Unavailable();
            }
        }
    }
}
