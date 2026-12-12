using WindEngine.Audio.Devices;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.MacCatalyst.Audio
{
    internal sealed unsafe class AppleInputQueue : IMicrophoneCapture
    {
        private const string AudioToolbox = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";
        private const int BlockBytes = 2048;
        private readonly MicrophoneBuffer samples = new(44100);
        private readonly Action restoreSession;
        private GCHandle handle;
        private nint queue;
        private volatile int error;
        public int SampleRate => 44100;

        public AppleInputQueue(Action restoreSession)
        {
            this.restoreSession = restoreSession;
            try
            {
                handle = GCHandle.Alloc(this);
                var format = new StreamFormat { Rate = SampleRate, Format = 0x6c70636d, Flags = 12, BytesPerPacket = 2,
                    FramesPerPacket = 1, BytesPerFrame = 2, Channels = 1, Bits = 16 };
                Check(AudioQueueNewInput(ref format, &Receive, GCHandle.ToIntPtr(handle), 0, 0, 0, out queue));
                for (int i = 0; i < 3; i++)
                {
                    Check(AudioQueueAllocateBuffer(queue, BlockBytes, out nint buffer));
                    Check(AudioQueueEnqueueBuffer(queue, buffer, 0, 0));
                }
                Check(AudioQueueStart(queue, 0));
            }
            catch { Dispose(); throw; }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Receive(nint user, nint queue, Buffer* buffer, nint time, uint packets, nint descriptions)
        {
            var self = (AppleInputQueue)GCHandle.FromIntPtr(user).Target!;
            self.samples.Write(new ReadOnlySpan<short>(buffer->Data, (int)(buffer->Size / 2)));
            self.error = AudioQueueEnqueueBuffer(queue, (nint)buffer, 0, 0);
        }

        private static void Check(int status)
        {
            if (status != 0) throw new IOException($"Audio Queue capture failed (OSStatus {status}).");
        }

        public int Read(Span<short> destination)
        {
            Check(error);
            return samples.Read(destination);
        }

        public void Dispose()
        {
            if (!handle.IsAllocated) return;
            if (queue != 0) AudioQueueDispose(queue, 1);
            queue = 0;
            handle.Free();
            restoreSession();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct StreamFormat
        {
            public double Rate;
            public uint Format, Flags, BytesPerPacket, FramesPerPacket, BytesPerFrame, Channels, Bits, Reserved;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Buffer { public uint Capacity; public void* Data; public uint Size; }

        [DllImport(AudioToolbox)] private static extern int AudioQueueNewInput(ref StreamFormat format,
            delegate* unmanaged[Cdecl]<nint, nint, Buffer*, nint, uint, nint, void> callback, nint user, nint loop, nint mode, uint flags, out nint queue);
        [DllImport(AudioToolbox)] private static extern int AudioQueueAllocateBuffer(nint queue, uint size, out nint buffer);
        [DllImport(AudioToolbox)] private static extern int AudioQueueEnqueueBuffer(nint queue, nint buffer, uint count, nint descriptions);
        [DllImport(AudioToolbox)] private static extern int AudioQueueStart(nint queue, nint time);
        [DllImport(AudioToolbox)] private static extern int AudioQueueDispose(nint queue, byte immediate);
    }
}
