using AVFoundation;
using AudioToolbox;
using CoreAudioTypes;
using Foundation;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.visionOS.Audio;

internal sealed class AudioSession : IDisposable
{
    private static readonly Lock sessionLock = new();
    private static int recording;
    private readonly List<NSObject> subscriptions = [];
    private AudioQueue? queue;
    private LegacyAudioDevice? device;
    private bool interrupted;
    private bool disposed;

    internal AudioSession()
    {
        var center = NSNotificationCenter.DefaultCenter;
        var main = NSOperationQueue.MainQueue;
        if (OperatingSystem.IsOSPlatformVersionAtLeast("visionos", 27))
        {
            subscriptions.Add(center.AddObserver(AVAudioSession.DidBecomeInactiveNotification.ToString(), null, main, _ => Interrupt(true)));
            subscriptions.Add(center.AddObserver(AVAudioSession.ResumptionRecommendationNotification.ToString(), null, main, _ => Interrupt(false)));
        }
        else
        {
            var key = AVAudioSession.InterruptionTypeKey;
            subscriptions.Add(center.AddObserver(AVAudioSession.InterruptionNotification.ToString(), null, main,
                note => Interrupt(note.UserInfo?.ObjectForKey(key) is NSNumber { Int32Value: 1 })));
        }
    }

    private void Interrupt(bool began)
    {
        if (disposed) return;
        interrupted = began;
        SetActive(device);
    }

    private static void Configure(bool capture)
    {
        var session = AVAudioSession.SharedInstance();
        if (!session.SetCategory(capture ? AVAudioSession.CategoryPlayAndRecord : AVAudioSession.CategoryAmbient, out var error) ||
            !session.SetActive(true, out error))
            throw new IOException(error?.LocalizedDescription ?? "Cannot configure the audio session.");
    }

    internal static void SetRecording(bool enabled)
    {
        lock (sessionLock)
        {
            int next = Math.Max(0, recording + (enabled ? 1 : -1));
            try
            {
                if ((next > 0) != (recording > 0)) Configure(next > 0);
                recording = next;
            }
            catch
            {
                Configure(recording > 0);
                throw;
            }
        }
    }

    // Native-endian, packed linear PCM. Input is mono Int16 and output is stereo Float32.
    internal static AudioStreamBasicDescription Pcm(bool signed16) => new()
    {
        SampleRate = 44100, FormatID = 0x6c70636d, FormatFlags = signed16 ? 12u : 9u,
        FramesPerPacket = 1, BytesPerFrame = signed16 ? 2u : 8u, BytesPerPacket = signed16 ? 2u : 8u,
        ChannelsPerFrame = signed16 ? 1u : 2u, BitsPerChannel = signed16 ? 16u : 32u
    };

    internal void SetActive(LegacyAudioDevice? active)
    {
        device = active;
        if (active == null || interrupted || disposed)
        {
            queue?.Dispose();
            queue = null;
        }
        else if (queue == null)
        {
            try
            {
                lock (sessionLock) Configure(recording > 0);
                queue = AudioQueue.StartOutput(Pcm(signed16: false), 1024 * 8, 3,
                    buffer => active.Render(MemoryMarshal.Cast<byte, float>(buffer)));
            }
            catch (Exception error) { Console.Error.WriteLine($"WindEngine audio session {error}"); }
        }
    }

    internal Exception? CallbackError => queue?.CallbackError;

    public void Dispose()
    {
        disposed = true;
        foreach (var observer in subscriptions)
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
            observer.Dispose();
        }
        subscriptions.Clear();
        SetActive(null);
    }
}
