using WindEngine.Audio.Devices;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Diagnostics;
using ManagedCodecs;
using ManagedCodecs.Aac;
using ManagedCodecs.Containers;
using ManagedCodecs.H264;

namespace WindEngine.Video.Managed;

/// <summary>Caller-thread MP4 playback with H.264 video and optional AAC audio.</summary>
public sealed class ManagedVideoBackend : IVideoBackend
{
    public IVideoPlayback Open(VideoClip clip, IGraphicsDriver graphics, IAudioDevice? audio) =>
        Open(clip, graphics, audio, null);

    /// <summary>Takes ownership of the optional alpha track, including on open failure.</summary>
    public IVideoPlayback Open(VideoClip clip, IGraphicsDriver graphics, IAudioDevice? audio, IVideoAlphaTrack? alpha) =>
        new ManagedPlayback(clip, graphics, audio, alpha);
}

/// <summary>Optional opacity for the top-left visible area of each decoded picture.</summary>
public interface IVideoAlphaTrack : IDisposable
{
    int Width { get; }
    int Height { get; }
    TimeSpan Duration { get; }
    /// <summary>Borrowed until the next call. Supply one constant byte or Width × Height bytes in row order.</summary>
    ReadOnlySpan<byte> GetOpacity(TimeSpan presentationTime);
}

internal sealed class ManagedPlayback : IVideoPlayback
{
    // A decode call cannot be interrupted mid-picture. Check both budgets between packets.
    private const int PacketBudget = 12;
    private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(3);
    private readonly Mp4Demuxer pictures, sound;
    private readonly VideoStreamInfo video;
    private readonly AudioStreamInfo audio;
    private readonly VideoPicture output;
    private readonly VideoPcmBuffer pcm;
    private readonly double videoBase, audioBase;
    private IEnumerator<Packet> videoPackets, audioPackets;
    private H264Decoder h264;
    private AacDecoder aac;
    private IReadOnlyList<VideoFrame> batch;
    private int next;
    private VideoFrame candidate;
    private AudioFrame pendingAudio;
    private double seconds, duration;
    private bool videoEof, audioEof, playing, seeking, disposed;
    private float volume = 1;

    internal ManagedPlayback(VideoClip clip, IGraphicsDriver graphics, IAudioDevice? device, IVideoAlphaTrack? alpha)
    {
        output = new VideoPicture(graphics, alpha);
        try
        {
            pictures = OpenTrack(clip, MediaTypes.Video);
            video = pictures.Video;
            if (video?.Codec != CodecIds.H264) throw new NotSupportedException("Expected an MP4 with an H.264 video track.");
            videoBase = video.TimeBase.ToDouble();
            duration = Math.Max(video.Duration * videoBase, alpha?.Duration.TotalSeconds ?? 0);
            if (device != null)
            {
                sound = OpenTrack(clip, MediaTypes.Audio);
                audio = sound.Audio;
                if (audio != null)
                {
                    if (audio.Codec != CodecIds.Aac) throw new NotSupportedException("Expected an AAC audio track.");
                    audioBase = audio.TimeBase.ToDouble();
                    duration = Math.Max(duration, audio.Duration * audioBase);
                    pcm = new VideoPcmBuffer(device);
                }
            }
            ResetDecoders();
        }
        catch (Exception error) { throw DisposalBatch.Preserve(error, Dispose); }
    }

    private static Mp4Demuxer OpenTrack(VideoClip clip, MediaTypes track)
    {
        var stream = clip.OpenRead();
        try { return new Mp4Demuxer(stream, track, leaveOpen: false); }
        catch (Exception error) { throw DisposalBatch.Preserve(error, stream.Dispose); }
    }

    public Image Frame => output.Frame;
    public int Width => output.Width ?? video.Width;
    public int Height => output.Height ?? video.Height;
    public TimeSpan Duration => TimeSpan.FromSeconds(duration);
    public TimeSpan Position => TimeSpan.FromSeconds(Math.Min(pcm?.IsActive == true ? pcm.Seconds : seconds, duration));
    public float Volume
    {
        get => volume;
        set { volume = value; if (pcm != null) pcm.Volume = value; }
    }

    public void SetPlaying(bool value)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        playing = value;
        if (!value && pcm?.IsActive == true)
        {
            pcm.Pause();
            seconds = pcm.Seconds;
        }
    }

    public void Seek(TimeSpan position)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        seconds = position >= Duration ? duration : Math.Max(0, position.TotalSeconds);
        pcm?.Reset(seconds);
        ReleaseDecoders();
        // Seek from a sync sample and let H.264 reorder B pictures before choosing what to show.
        pictures.Seek((long)(seconds / videoBase), video.StreamIndex);
        // Edited MP4s can carry AAC overlap samples before presentation time zero.
        // Decode the preroll and let the PCM writer trim to the requested sample.
        if (audio != null)
            sound.Seek((long)Math.Floor((seconds - 0.1) / audioBase), audio.StreamIndex);
        seeking = true;
        output.Hide();
        ResetDecoders();
    }

    private void ResetDecoders()
    {
        h264 = new H264Decoder(video) { Threads = 1 };
        videoPackets = pictures.ReadPackets().GetEnumerator();
        videoEof = false;
        audioEof = audio == null;
        if (audio != null)
        {
            aac = new AacDecoder(audio) { Threads = 1 };
            audioPackets = sound.ReadPackets().GetEnumerator();
        }
    }

    public bool Advance(TimeSpan elapsed)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (playing && pcm == null) seconds += elapsed.TotalSeconds;
        if (pcm != null && playing)
        {
            PumpAudio();
            pcm.UpdateOutput(elapsed);
            // Presentation times need not fall on an exact device sample.
            seconds = Math.Max(seconds, pcm.Seconds);
        }
        PumpVideo();
        return videoEof && batch == null && audioEof && seconds >= duration;
    }

    private void PumpAudio()
    {
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; !audioEof && i < PacketBudget && pcm.HasRoom; i++)
        {
            if (pendingAudio == null)
            {
                if (!audioPackets.MoveNext()) { audioEof = true; break; }
                pendingAudio = aac.Decode(audioPackets.Current);
            }
            if (pendingAudio.SampleCount == 0)
            {
                pendingAudio = null;
                if (Stopwatch.GetElapsedTime(start) >= Slice) break;
                continue;
            }
            double timestamp = pendingAudio.Pts * audioBase;
            // The last AAC packet can decode a full block even for a shorter MP4 edit.
            var packet = audioPackets.Current;
            double end = timestamp + (double)pendingAudio.SampleCount / pendingAudio.SampleRate;
            if (packet.Duration > 0) end = Math.Min(end, (packet.Pts + packet.Duration) * audioBase);
            duration = Math.Max(duration, end);
            if (!pcm.Append(pendingAudio, timestamp, end)) break;
            pendingAudio = null;
            if (Stopwatch.GetElapsedTime(start) >= Slice) break;
        }
    }

    private void PumpVideo()
    {
        long start = Stopwatch.GetTimestamp();
        int packets = 0;
        for (;;)
        {
            while (batch != null && next < batch.Count)
            {
                var frame = batch[next];
                if (frame.Pts * videoBase > seconds + 0.000001) { PresentCandidate(); return; }
                candidate?.Dispose();
                candidate = frame;
                next++;
            }
            batch = null;
            if (videoEof) { PresentCandidate(); return; }
            if (packets > 0 && (packets >= PacketBudget || Stopwatch.GetElapsedTime(start) >= Slice))
            {
                if (!seeking) PresentCandidate();
                return;
            }
            if (videoPackets.MoveNext())
            {
                var packet = videoPackets.Current;
                if (!packet.Discard) duration = Math.Max(duration, (packet.Pts + packet.Duration) * videoBase);
                batch = h264.Decode(packet);
            }
            else
            {
                batch = h264.Flush();
                videoEof = true;
            }
            next = 0;
            packets++;
        }
    }

    private void PresentCandidate()
    {
        if (candidate == null) return;
        try { output.Present(candidate, video); seeking = false; }
        finally { candidate.Dispose(); candidate = null; }
    }

    private void ReleaseDecoders()
    {
        // Only returned pictures and packet enumerators own disposable storage.
        using var videoReader = videoPackets;
        using var audioReader = audioPackets;
        using var last = candidate;
        candidate = null;
        videoPackets = audioPackets = null;
        pendingAudio = null;
        h264 = null;
        aac = null;
        var remaining = batch;
        batch = null;
        if (remaining != null)
            for (; next < remaining.Count; next++) remaining[next].Dispose();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        var cleanup = new DisposalBatch();
        cleanup.Dispose(pcm);
        cleanup.Run(ReleaseDecoders);
        cleanup.Dispose(sound);
        cleanup.Dispose(pictures);
        cleanup.Dispose(output);
        cleanup.ThrowIfFailed("Video playback cleanup failed.");
    }
}
