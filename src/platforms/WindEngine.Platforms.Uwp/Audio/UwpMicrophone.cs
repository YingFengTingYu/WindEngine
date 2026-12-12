using WindEngine.Audio.Devices;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Media.Render;
using WinRT;

namespace WindEngine.Platforms.Uwp.Audio
{
    internal sealed class UwpMicrophone : IMicrophoneCapture
    {
        private readonly AudioGraph graph;
        private AudioDeviceInputNode? input;
        private AudioFrameOutputNode? frames;
        private readonly MicrophoneBuffer samples = new(48000);
        private readonly object gate = new();
        private Exception? failure;
        private bool closed;
        private UwpMicrophone(AudioGraph graph) => this.graph = graph;
        public int SampleRate => 48000;

        internal static async Task<IMicrophoneCapture> OpenAsync()
        {
            var graphResult = await AudioGraph.CreateAsync(new AudioGraphSettings(AudioRenderCategory.GameMedia));
            if (graphResult.Status != AudioGraphCreationStatus.Success) throw new IOException($"AudioGraph: {graphResult.Status}.");
            var session = new UwpMicrophone(graphResult.Graph);
            try
            {
                var inputResult = await session.graph.CreateDeviceInputNodeAsync(MediaCategory.Other);
                if (inputResult.Status == AudioDeviceNodeCreationStatus.AccessDenied) throw new UnauthorizedAccessException("Microphone access denied.");
                if (inputResult.Status != AudioDeviceNodeCreationStatus.Success) throw new IOException($"Microphone input: {inputResult.Status}.");
                session.input = inputResult.DeviceInputNode;
                var format = AudioEncodingProperties.CreatePcm(48000, 1, 32);
                format.Subtype = MediaEncodingSubtypes.Float;
                session.frames = session.graph.CreateFrameOutputNode(format);
                session.input.AddOutgoingConnection(session.frames);
                session.graph.QuantumProcessed += session.OnQuantum;
                session.graph.UnrecoverableErrorOccurred += session.OnError;
                session.graph.Start();
                return session;
            }
            catch { session.Dispose(); throw; }
        }

        private void OnError(AudioGraph sender, AudioGraphUnrecoverableErrorOccurredEventArgs args)
        {
            lock (gate) failure = new IOException($"Microphone graph stopped: {args.Error}.");
        }

        private unsafe void OnQuantum(AudioGraph sender, object args)
        {
            lock (gate)
            {
                if (closed || failure != null) return;
                try
                {
                    using var frame = frames!.GetFrame();
                    using var buffer = frame.LockBuffer(AudioBufferAccessMode.Read);
                    using var reference = buffer.CreateReference();
                    using var handle = MarshalInterface<IMemoryBufferReference>.CreateMarshaler(reference);
                    Guid iid = new("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D");
                    Marshal.ThrowExceptionForHR(Marshal.QueryInterface(handle.ThisPtr, in iid, out nint access));
                    try
                    {
                        byte* data;
                        uint capacity;
                        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, byte**, uint*, int>)(*(void***)access)[3])(access, &data, &capacity));
                        var values = new ReadOnlySpan<float>(data, checked((int)(Math.Min(capacity, buffer.Length) / sizeof(float))));
                        Span<short> converted = stackalloc short[512];
                        while (!values.IsEmpty)
                        {
                            int n = Math.Min(values.Length, converted.Length);
                            for (int i = 0; i < n; i++) converted[i] = (short)Math.Clamp(values[i] * 32768f, -32768f, 32767f);
                            samples.Write(converted[..n]);
                            values = values[n..];
                        }
                    }
                    finally { Marshal.Release(access); }
                }
                catch (Exception ex) { failure = ex; }
            }
        }

        public int Read(Span<short> destination)
        {
            lock (gate)
            {
                if (failure != null) throw new IOException("AudioGraph capture failed.", failure);
                return samples.Read(destination);
            }
        }

        public void Dispose()
        {
            lock (gate) { if (closed) return; closed = true; }
            graph.QuantumProcessed -= OnQuantum;
            graph.UnrecoverableErrorOccurred -= OnError;
            graph.Stop();
            input?.Dispose();
            frames?.Dispose();
            graph.Dispose();
        }
    }
}
