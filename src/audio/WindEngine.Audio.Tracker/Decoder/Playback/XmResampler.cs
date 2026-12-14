#nullable enable
using System;
// Kaiser tables and interpolation adapted from OpenMPT 0.8.7, Tables.cpp and IntMixer.h.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
// Copyright (c) 1997-2003 Olivier Lapicque. BSD-3-Clause;
// see licenses/components/Mo3/LICENSE.OpenMPT.txt in the repository.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
#endif

namespace WindEngine.Audio.Tracker.Decoder.Playback
{
    internal static partial class XmResampler
    {
        private static readonly short[] kaiser = CreateTable(9.6377, 0.97);
        private static readonly short[] downsample13 = CreateTable(8.5, 0.5);
        private static readonly short[] downsample2 = CreateTable(7, 0.425);
        public static void Prepare() => _ = kaiser.Length;
        private static short[] CreateTable(double beta, double cutoff)
        {
            short[] table = new short[4096 * 8];
            double denominator = BesselZero(beta);
            double pi = 4 * Math.Atan(1) * cutoff;
            for (int index = 0; index < table.Length; index++)
            {
                int source = (7 - (index & 7)) * 4096 + (index >> 3);
                double coefficient = 1;
                if (source != 4 * 4096)
                {
                    double x = (source - 4 * 4096) / 4096.0;
                    double angle = x * pi;
                    coefficient = Math.Sin(angle) * BesselZero(beta * Math.Sqrt(1 - x * x / 16)) / (denominator * angle);
                }

                table[index] = (short)Math.Clamp((int)Math.Round(coefficient * cutoff * 32768, MidpointRounding.AwayFromZero), short.MinValue, short.MaxValue);
            }

            return table;
        }

        private static double BesselZero(double value)
        {
            double sum = 1;
            double delta = 1;
            double divisor = 0;
            do
            {
                divisor += 2;
                delta = delta * value * value / (divisor * divisor);
                sum += delta;
            }
            while (delta > 1E-7 * sum);
            return sum;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Interpolate(ref XmChannel channel, Mo3Interpolation interpolation, int sampleChannel = 0)
        {
            Mo3Sample sample = channel.Sample!;
            ReadOnlySpan<short> data = sample.Data.Span;
            int position = (int)(channel.Position >> 32);
            uint fraction = (uint)channel.Position;
            bool wrapLookbehind = sample.LoopMode == Mo3LoopMode.Forward && channel.HasLooped || sample.LoopMode != Mo3LoopMode.None && position >= Math.Max(sample.LoopStart, sample.LoopEnd - 16);
            if (interpolation == Mo3Interpolation.Nearest || channel.Increment == 0x100000000L)
            {
                return Get(data, sample, position + (int)(fraction >> 31), wrapLookbehind, sampleChannel);
            }

            if (interpolation == Mo3Interpolation.Linear)
            {
                int current = Get(data, sample, position, wrapLookbehind, sampleChannel);
                int next = Get(data, sample, position + 1, wrapLookbehind, sampleChannel);
                return current + ((int)(fraction >> 18) * (next - current)) / 16384;
            }

            if (interpolation == Mo3Interpolation.Cubic)
            {
                int offset = (int)(fraction >> 24) * 4;
                int sum = 0;
                for (int tap = 0; tap < 4; tap++)
                {
                    sum = unchecked(sum + Get(data, sample, position + tap - 1, wrapLookbehind, sampleChannel) * cubicTable[offset + tap]);
                }

                return sum / 16384;
            }

            if (interpolation == Mo3Interpolation.WindowedFir)
            {
                int offset = (int)(((fraction >> 16) + 4) & 0x1FFF8);
                int low = 0;
                int high = 0;
                for (int tap = 0; tap < 4; tap++)
                {
                    low = unchecked(low + Get(data, sample, position + tap - 3, wrapLookbehind, sampleChannel) * firTable[offset + tap]);
                    high = unchecked(high + Get(data, sample, position + tap + 1, wrapLookbehind, sampleChannel) * firTable[offset + tap + 4]);
                }

                return unchecked(low / 2 + high / 2) / 16384;
            }

            short[] table = GetSincTable(channel.Increment);
            int coefficient = (int)(fraction >> 20) * 8;
            int accumulator = 0;
            // Most samples are far from a boundary; avoid loop mapping in the hot path.
            int end = sample.LoopMode == Mo3LoopMode.None ? sample.Length : sample.LoopEnd;
            int start = wrapLookbehind ? sample.LoopStart : 0;
            if (sample.Channels == 1 && position >= start + 3 && position + 4 < end)
            {
                // The branch above proves all eight samples are inside the current contiguous region.
                accumulator = Dot8(ref Unsafe.Add(ref MemoryMarshal.GetReference(data), position - 3), ref table[coefficient]);
            }
            else
            {
                for (int tap = 0; tap < 8; tap++)
                {
                    accumulator = unchecked(accumulator + Get(data, sample, position + tap - 3, wrapLookbehind, sampleChannel) * table[coefficient + tap]);
                }
            }

            return accumulator / 32768;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static short[] GetSincTable(long increment) => increment > 0x130000000L ? (increment > 0x180000000L ? downsample2 : downsample13) : kaiser;
        // Both references must address at least eight consecutive int16 values.
        // Integer addition wraps exactly as in the scalar mixer; no floating-point reduction is involved.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int Dot8(ref short samples, ref short coefficients)
        {
#if NET8_0_OR_GREATER
            if (Vector128.IsHardwareAccelerated)
            {
                Vector128<short> values = Vector128.LoadUnsafe(ref samples);
                Vector128<short> weights = Vector128.LoadUnsafe(ref coefficients);
                (Vector128<int> valuesLow, Vector128<int> valuesHigh) = Vector128.Widen(values);
                (Vector128<int> weightsLow, Vector128<int> weightsHigh) = Vector128.Widen(weights);
                return Vector128.Sum(valuesLow * weightsLow + valuesHigh * weightsHigh);
            }

#endif
            int accumulator = 0;
            for (int tap = 0; tap < 8; tap++)
            {
                accumulator = unchecked(accumulator + Unsafe.Add(ref samples, tap) * Unsafe.Add(ref coefficients, tap));
            }

            return accumulator;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Get(ReadOnlySpan<short> data, Mo3Sample sample, int index, bool hasLooped, int sampleChannel)
        {
            if (sample.LoopMode != Mo3LoopMode.None)
            {
                int start = sample.LoopStart;
                int end = sample.LoopEnd;
                int length = end - start;
                if (index >= end || (hasLooped && index < start))
                {
                    if (sample.LoopMode == Mo3LoopMode.Forward)
                    {
                        index = start + PositiveRemainder(index - start, length);
                    }
                    else
                    {
                        // FT2/OpenMPT repeats the endpoint at a bidirectional turn.
                        int cycle = length * 2 - (sample.ItPingPong ? 1 : 0);
                        int reflected = PositiveRemainder(index - start, cycle);
                        index = start + (reflected < length ? reflected : cycle - 1 - reflected);
                    }
                }
            }

            return PortableLibraryCompat.ReadAt(data, Math.Clamp(index, 0, sample.Length - 1) * sample.Channels + sampleChannel);
        }

        private static int PositiveRemainder(int value, int divisor)
        {
            int result = value % divisor;
            return result < 0 ? result + divisor : result;
        }
    }
}
