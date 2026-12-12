using WindEngine.Platforms.Linux.Audio;
using System.Diagnostics;
using WindEngine;
using WindEngine.Platforms.Linux;

internal static class MicrophoneSmoke
{
    internal static void Run(bool unavailable)
    {
        if (unavailable)
        {
            try
            {
                using var unexpected = PulseMicrophone.OpenAsync("WindEngine unavailable input").GetAwaiter().GetResult();
                throw new InvalidOperationException("Expected recording startup to fail.");
            }
            catch (IOException) { Console.WriteLine("PASS: recording startup reports an unavailable audio server."); }
            return;
        }

        using var microphone = PulseMicrophone.OpenAsync("WindEngine recording smoke").GetAwaiter().GetResult();
        int rate = microphone.SampleRate;
        if (rate != 48000) throw new InvalidOperationException($"Unexpected sample rate: {rate}");
        var block = new short[rate / 10];
        long start = Stopwatch.GetTimestamp();
        double amplitude = 0, unrelated = 0;
        int used = 0;
        while (Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5))
        {
            used += microphone.Read(block.AsSpan(used));
            if (used < block.Length) { Thread.Sleep(5); continue; }
            amplitude = TonePower(block, rate, 440);
            unrelated = TonePower(block, rate, 660);
            if (amplitude > 1200 && unrelated < amplitude / 8) break;
            used = 0;
        }
        if (used != block.Length || amplitude <= 1200 || unrelated >= amplitude / 8)
            throw new InvalidOperationException($"Monitor tone mismatch: {amplitude:F1}, adjacent={unrelated:F1}.");
        Console.WriteLine($"PASS: explicit Linux microphone capture, {rate} Hz mono PCM16, 440 Hz monitor tone amplitude={amplitude:F1}.");
    }

    private static double TonePower(short[] block, int rate, int hz)
    {
        double sin = 0, cos = 0;
        for (int i = 0; i < block.Length; i++)
        {
            var (s, c) = Math.SinCos(i * Math.Tau * hz / rate);
            sin += block[i] * s;
            cos += block[i] * c;
        }
        return Math.Sqrt(sin * sin + cos * cos) / block.Length;
    }
}
