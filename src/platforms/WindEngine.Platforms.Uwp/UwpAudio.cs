using WindEngine;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.MediaProperties;
using Windows.Media.Render;
using WinRT;

namespace WindEngine.Platforms.Uwp
{
    internal sealed class UwpAudio : IAudioDevice, IDisposable
    {
        private const int SampleRate = 48000;
        private const int Channels = 2;
        private const int BlockFrames = 512;
        private readonly PcmSourceSet sounds = new();
        private readonly BufferedPcmBus music = new(new AudioFormat(SampleRate, Channels), BlockFrames, 4096, 8704, true);
        private readonly AudioOutputLimiter limiter = new(SampleRate);
        private readonly float[] samples = new float[BlockFrames * Channels];
        private AudioGraph? graph;
        private AudioDeviceOutputNode? output;
        private AudioFrameInputNode? input;
        private bool running;
        public AudioFormat MixFormat => new(SampleRate, Channels);

        public void Start()
        {
            try
            {
                AudioGraphSettings settings = new(AudioRenderCategory.GameMedia);
                CreateAudioGraphResult result = AudioGraph.CreateAsync(settings).AsTask().GetAwaiter().GetResult();
                if (result.Status != AudioGraphCreationStatus.Success)
                {
                    System.Diagnostics.Trace.WriteLine($"AudioGraph initialization: {result.Status}");
                    return;
                }

                graph = result.Graph;
                CreateAudioDeviceOutputNodeResult outputResult = graph.CreateDeviceOutputNodeAsync().AsTask().GetAwaiter().GetResult();
                if (outputResult.Status != AudioDeviceNodeCreationStatus.Success)
                {
                    System.Diagnostics.Trace.WriteLine($"AudioGraph output: {outputResult.Status}");
                    return;
                }

                output = outputResult.DeviceOutputNode;
                AudioEncodingProperties format = AudioEncodingProperties.CreatePcm(SampleRate, Channels, 32);
                format.Subtype = MediaEncodingSubtypes.Float;
                input = graph.CreateFrameInputNode(format);
                input.AddOutgoingConnection(output);
                input.QuantumStarted += OnQuantumStarted;
                input.AudioFrameCompleted += OnFrameCompleted;
                SetActive(true);
            }
            catch (Exception exception) when (exception is ExternalException or InvalidOperationException)
            {
                System.Diagnostics.Trace.WriteLine($"AudioGraph unavailable: {exception}");
            }
        }

        public void SetActive(bool active)
        {
            if (input == null || running == active)
            {
                return;
            }

            if (active)
            {
                graph!.Start();
            }
            else
            {
                graph!.Stop();
                input.DiscardQueuedFrames();
            }

            running = active;
        }

        public void RegisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                music.RegisterSource(source);
            }
            else
            {
                sounds.Add(source);
            }
        }

        public void UnregisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                music.UnregisterSource(source);
            }
            else
            {
                sounds.Remove(source);
            }
        }

        public void WithAudioLock(AudioBus bus, Action action)
        {
            if (bus == AudioBus.Music)
            {
                music.WithLock(action);
            }
            else
            {
                sounds.WithLock(action);
            }
        }

        public bool TryWithAudioLock(AudioBus bus, Action action) => bus == AudioBus.Music ? music.TryWithLock(action) : sounds.TryWithLock(action);
        public void DiscardBufferedAudio(AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                music.Discard();
            }
        }

        public void PumpAudio() => music.Pump();
        public void FlushAudio()
        {
        }

        public void Dispose()
        {
            graph?.Stop();
            if (input != null)
            {
                input.QuantumStarted -= OnQuantumStarted;
                input.DiscardQueuedFrames();
                input.AudioFrameCompleted -= OnFrameCompleted;
                input.Dispose();
            }

            output?.Dispose();
            graph?.Dispose();
            music.Dispose();
        }

        private static void OnFrameCompleted(AudioFrameInputNode sender, AudioFrameCompletedEventArgs args) => args.Frame.Dispose();
        private void OnQuantumStarted(AudioFrameInputNode sender, FrameInputNodeQuantumStartedEventArgs args)
        {
            int frames = args.RequiredSamples;
            if (frames <= 0)
            {
                return;
            }

            AudioFrame frame = new(checked((uint)(frames * Channels * sizeof(float))));
            try
            {
                using (AudioBuffer buffer = frame.LockBuffer(AudioBufferAccessMode.Write))
                {
                    using IMemoryBufferReference reference = buffer.CreateReference();
                    FillFrame(reference, frames);
                }

                sender.AddFrame(frame);
            }
            catch (Exception exception)
            {
                frame.Dispose();
                System.Diagnostics.Trace.WriteLine($"AudioGraph frame: {exception}");
            }
        }

        private unsafe void FillFrame(IMemoryBufferReference reference, int frames)
        {
            Guid byteAccessId = new("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D");
            using IObjectReference handle = MarshalInterface<IMemoryBufferReference>.CreateMarshaler(reference);
            nint source = handle.ThisPtr;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(source, in byteAccessId, out nint byteAccess));
            try
            {
                byte* bytes = null;
                uint capacity = 0;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, byte**, uint*, int>)(*(void***)byteAccess)[3])(byteAccess, &bytes, &capacity));
                if (capacity < frames * Channels * sizeof(float))
                {
                    throw new InvalidOperationException("AudioGraph returned a short frame buffer.");
                }

                Span<float> destination = new(bytes, frames * Channels);
                while (!destination.IsEmpty)
                {
                    int blockSamples = Math.Min(destination.Length, samples.Length);
                    int blockFrames = blockSamples / Channels;
                    Array.Clear(samples, 0, blockSamples);
                    music.MixInto(samples, blockFrames);
                    foreach (IPcmSource sound in sounds.Snapshot)
                    {
                        sound.MixInto(samples, blockFrames);
                    }

                    Span<float> block = samples.AsSpan(0, blockSamples);
                    limiter.ProcessFloat32(block, blockFrames);
                    block.CopyTo(destination);
                    destination = destination[blockSamples..];
                }
            }
            finally
            {
                Marshal.Release(byteAccess);
            }
        }
    }
}
