namespace WindEngine.Audio.Devices
{
    /// <summary>A live mono PCM16 input. Read returns the samples available now, including zero.</summary>
    public interface IMicrophoneCapture : IDisposable
    {
        int SampleRate { get; }
        int Read(Span<short> destination);
    }

    /// <summary>One foreground capture session, explicitly started by the game. App owns its lifetime.</summary>
    public sealed class Microphone : IDisposable
    {
        private readonly object gate = new();
        private IMicrophoneCapture capture;
        private bool opening, suspended, disposed;
        private long generation;
        internal Func<Task<IMicrophoneCapture>> Open { get; set; }
        public bool IsSupported => Open != null;
        public int SampleRate { get { lock (gate) return capture?.SampleRate ?? 0; } }

        public async Task StartAsync()
        {
            long version;
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (suspended || opening || capture != null) throw new InvalidOperationException("Microphone unavailable while inactive, opening or recording.");
                if (Open == null) throw new PlatformNotSupportedException("The host has no microphone input.");
                opening = true;
                version = generation;
            }
            IMicrophoneCapture opened = null;
            try
            {
                opened = await Open().ConfigureAwait(false) ?? throw new IOException("No microphone available.");
                lock (gate)
                {
                    if (version != generation || suspended) throw new OperationCanceledException("Microphone start was interrupted.");
                    capture = opened;
                    opened = null;
                }
            }
            finally
            {
                try { opened?.Dispose(); }
                finally { lock (gate) opening = false; }
            }
        }

        public int Read(Span<short> destination)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                return capture?.Read(destination) ?? 0;
            }
        }

        public void Stop()
        {
            lock (gate)
            {
                generation++;
                var previous = capture;
                capture = null;
                previous?.Dispose();
            }
        }

        internal void SetActive(bool active)
        {
            lock (gate)
            {
                suspended = !active;
                if (!active && (opening || capture != null)) Stop();
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                disposed = true;
                Stop();
            }
        }
    }

    /// <summary>A bounded buffer for host audio callbacks. On overflow it retains the newest samples.</summary>
    public sealed class MicrophoneBuffer
    {
        private readonly short[] samples;
        private int head, count;
        public MicrophoneBuffer(int capacity)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
            samples = new short[capacity];
        }

        public void Write(ReadOnlySpan<short> input)
        {
            lock (samples)
            {
                if (input.Length > samples.Length) input = input[^samples.Length..];
                int discard = Math.Max(0, count - (samples.Length - input.Length));
                head = (head + discard) % samples.Length;
                count -= discard;
                int tail = (head + count) % samples.Length;
                int first = Math.Min(input.Length, samples.Length - tail);
                input[..first].CopyTo(samples.AsSpan(tail));
                input[first..].CopyTo(samples);
                count += input.Length;
            }
        }

        public int Read(Span<short> destination)
        {
            lock (samples)
            {
                int length = Math.Min(count, destination.Length);
                int first = Math.Min(length, samples.Length - head);
                samples.AsSpan(head, first).CopyTo(destination);
                samples.AsSpan(0, length - first).CopyTo(destination[first..]);
                head = (head + length) % samples.Length;
                count -= length;
                return length;
            }
        }
    }
}
