namespace WindEngine.Platforms.iOS.Legacy;

internal static unsafe partial class ManagedHost
{
    [StructLayout(LayoutKind.Sequential)]
    struct StreamFormat
    {
        internal double Rate;
        internal uint Format, Flags, BytesPerPacket, FramesPerPacket, BytesPerFrame, Channels, Bits, Reserved;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Buffer { internal uint Capacity; internal float* Data; internal uint Size; }
    [DllImport("__Internal")]
    static extern int AudioQueueNewOutput(ref StreamFormat format,
        delegate* unmanaged<nint, nint, Buffer*, void> callback, nint data, nint loop, nint mode, uint flags, out nint queue);
    [DllImport("__Internal")] static extern int AudioQueueAllocateBuffer(nint queue, uint size, out Buffer* buffer);
    [DllImport("__Internal")] static extern int AudioQueueEnqueueBuffer(nint queue, Buffer* buffer, uint count, nint packets);
    [DllImport("__Internal")] static extern int AudioQueueStart(nint queue, nint timestamp);
    [DllImport("__Internal")] static extern int AudioQueuePause(nint queue);
    [DllImport("__Internal")] static extern int AudioQueueStop(nint queue, byte immediate);
    [DllImport("__Internal")] static extern int AudioQueueDispose(nint queue, byte immediate);
    static nint output;
    const int Frames = 1024, Bytes = Frames * 2 * sizeof(float);

    internal static bool ConfigureAudio(bool recording)
    {
        using var pool = new AutoreleasePool();
        nint session = AVAudioSession.SharedInstance();
        if (AVAudioSession.SetCategory(session, Field(recording ? "AVAudioSessionCategoryPlayAndRecord" : "AVAudioSessionCategoryPlayback"), 1, 0) == 0)
            return false;
        if (AVAudioSession.SetActive(session, 1, 0) != 0) return true;
        if (recording) AVAudioSession.SetCategory(session, Field("AVAudioSessionCategoryPlayback"), 1, 0);
        return false;
    }
    internal static int StartAudio()
    {
        ConfigureAudio(false);
        StreamFormat format = new() { Rate = 44100, Format = 0x6c70636d, Flags = 9, BytesPerPacket = 8, FramesPerPacket = 1, BytesPerFrame = 8, Channels = 2, Bits = 32 };
        int status = AudioQueueNewOutput(ref format, &Fill, 0, 0, 0, 0, out output);
        if (status != 0) return status;
        for (int i = 0; i < 3; i++)
        {
            status = AudioQueueAllocateBuffer(output, Bytes, out var buffer);
            if (status != 0) return status;
            new Span<byte>(buffer->Data, Bytes).Clear();
            buffer->Size = Bytes;
            status = AudioQueueEnqueueBuffer(output, buffer, 0, 0);
            if (status != 0) return status;
        }
        return AudioQueueStart(output, 0);
    }
    [UnmanagedCallersOnly]
    static void Fill(nint user, nint queue, Buffer* buffer)
    {
        try
        {
            using var pool = new AutoreleasePool();
            host?.Audio(buffer->Data, Frames);
            buffer->Size = Bytes;
            AudioQueueEnqueueBuffer(queue, buffer, 0, 0);
        }
        catch (Exception e) { Failure(e); }
    }
    [UnmanagedCallersOnly]
    static void Interrupted(nint self, nint cmd, nint note)
    {
        try
        {
            var key = Field("AVAudioSessionInterruptionTypeKey");
            nuint kind = NSNumber.UnsignedIntegerValue(NSDictionary.ObjectForKey(NSNotification.UserInfo(note), key));
            if (kind == 1) SetAudioActive(0);
            else if (IsApplicationActive() != 0) SetAudioActive(1);
        }
        catch (Exception e) { Failure(e); }
    }
    internal static void SetAudioActive(int active)
    {
        if (output == 0) return;
        if (active == 0) AudioQueuePause(output);
        else
        {
            AVAudioSession.SetActive(AVAudioSession.SharedInstance(), 1, 0);
            AudioQueueStart(output, 0);
        }
    }
    static void StopAudio()
    {
        if (output == 0) return;
        AudioQueueStop(output, 1);
        AudioQueueDispose(output, 1);
        output = 0;
    }
}
