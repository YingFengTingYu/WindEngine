namespace WindEngine.Audio.Interactive;

public readonly record struct MusicPosition(uint Segment, long LocalFrame, long Beat, int Layers, long? TransitionFrame);
public sealed record InteractiveAudioDiagnostics(AudioStatistics Statistics, int SoundVoices, long ReservedVoices,
    int VoiceLimit, int PreparedObjects, long ResidentSoundBytes, long CachedPcmBytes, long CachedPcmBudgetBytes,
    long EncodedScoreBytes, int StreamBufferBytes, long StreamUnderruns, IReadOnlyDictionary<string, long> BusReservations,
    IReadOnlyList<MusicPosition> Music);

public sealed partial class AudioEventPlayer : IAudioDiagnosticsProvider
{
    /// <summary>Owner-thread snapshot. Service reservations and loader cache sizes are shared totals.
    /// Resident sizes describe this bank and exclude buffers retained only by active programs.</summary>
    public InteractiveAudioDiagnostics CaptureDiagnostics()
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        var positions = new List<MusicPosition>();
        int voices = sounds.Count, prepared = 0, buffers = stream?.AllocatedBytes ?? 0;
        foreach (var scope in AllObjects())
        {
            if (scope.Graph != null || scope.Music != null) prepared++;
            voices += scope.Graph?.VoiceCount ?? 0;
            scope.Music?.Capture(positions);
            buffers += scope.Music?.BufferBytes ?? 0;
        }
        var buses = new Dictionary<string, long>();
        foreach (var item in events)
            foreach (var (id, cost) in item.Cost.Buses)
            {
                string name = catalog.BusNames.GetValueOrDefault(id) ?? id.ToString();
                buses[name] = buses.GetValueOrDefault(name) + cost;
            }
        var cache = catalog.Bank?.Cache;
        return new(Statistics, voices, VoiceBudget.Reserved, VoiceBudget.Limit, prepared,
            catalog.Clips.Values.Distinct().Sum(c => c.Buffer.Samples.Length * (long)sizeof(short)),
            cache?.Bytes ?? 0, cache?.Budget ?? 0, catalog.Encoded.Values.Distinct().Sum(data => (long)data.Length),
            buffers, StreamUnderruns, buses, positions);
    }

    IEnumerable<string> IAudioDiagnosticsProvider.DescribeAudio()
    {
        var d = CaptureDiagnostics();
        var s = d.Statistics;
        yield return $"SFX {d.SoundVoices}    Reserved {d.ReservedVoices}/{d.VoiceLimit}    Events {s.ActiveEvents}    Objects {s.Objects}";
        yield return $"Pending {s.ScheduledActions}    Stolen {s.Stolen}    Rejected {s.Rejected}    Stream underruns {d.StreamUnderruns}";
        yield return $"PCM {d.ResidentSoundBytes / 1048576d:F2} MiB    Cache {d.CachedPcmBytes / 1048576d:F2}/{d.CachedPcmBudgetBytes / 1048576d:F2} MiB";
        yield return $"Score {d.EncodedScoreBytes / 1048576d:F2} MiB    Stream buffer {d.StreamBufferBytes / 1024} KiB    Programs {s.MusicPrograms}";
        if (d.BusReservations.Count > 0)
            yield return "Buses    " + string.Join("    ", d.BusReservations.Take(5).Select(x => $"{x.Key} {x.Value}"));
        foreach (var m in d.Music.Take(3))
            yield return $"Segment {m.Segment}    Frame {m.LocalFrame}    Beat {m.Beat}    Layers {m.Layers}    Next {m.TransitionFrame?.ToString() ?? "-"}";
    }
}
