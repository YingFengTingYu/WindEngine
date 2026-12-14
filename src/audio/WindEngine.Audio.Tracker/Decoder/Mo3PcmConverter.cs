#nullable enable
using System;
// Float-to-int16 conversion follows OpenMPT 0.8.7 SampleConvert.hpp.
// Copyright (c) 2004-2026, OpenMPT Project Developers and Contributors.
// Copyright (c) 1997-2003, Olivier Lapicque.
// BSD-3-Clause; see licenses/components/Mo3/LICENSE.OpenMPT.txt.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
#endif

namespace WindEngine.Audio.Tracker.Decoder
{
    internal static class Mo3PcmConverter
    {
        internal static void Convert(ReadOnlySpan<float> input, Span<short> output, MidpointRounding rounding)
        {
            if (input.Length != output.Length)
            {
                throw new ArgumentException("PCM input and output lengths must match.");
            }

            int index = 0;
#if NET8_0_OR_GREATER
            // The nearest-even vector fallback is slower than scalar in baseline NativeAOT.
            if (rounding == MidpointRounding.AwayFromZero && Vector128.IsHardwareAccelerated)
            {
                index = ConvertAwayVector(input, output);
            }

#endif
            for (; index < input.Length; index++)
            {
                float value = PortableLibraryCompat.ReadAt(input, index);
                RequireFinite(value);
                float scaled = Math.Clamp(value, -1f, 1f) * 32768f;
                output[index] = (short)Math.Clamp((int)MathF.Round(scaled, rounding), short.MinValue, short.MaxValue);
            }
        }

#if NET8_0_OR_GREATER
        // Keep this separate so MPEG-only cold loads do not JIT an unused vector loop.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ConvertAwayVector(ReadOnlySpan<float> input, Span<short> output)
        {
            ref float source = ref MemoryMarshal.GetReference(input);
            ref short target = ref MemoryMarshal.GetReference(output);
            int index = 0;
            for (; index <= input.Length - 8; index += 8)
            {
                Vector128<float> low = Vector128.LoadUnsafe(ref source, (nuint)index);
                Vector128<float> high = Vector128.LoadUnsafe(ref source, (nuint)(index + 4));
                RequireFinite(low);
                RequireFinite(high);
                Vector128<short> samples = Vector128.Narrow(QuantizeAway(low), QuantizeAway(high));
                samples.StoreUnsafe(ref target, (nuint)index);
            }

            return index;
        }

        // No FMA, reduction, or architecture-specific instructions: preserve each scalar operation.
        // Vorbis follows non-MSVC SC::Convert (away); MPEG keeps its separate nearest-even rule.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<int> QuantizeAway(Vector128<float> value)
        {
            Vector128<float> clamped = Vector128.Min(Vector128.Max(value, Vector128.Create(-1f)), Vector128.Create(1f));
            Vector128<float> scaled = clamped * Vector128.Create(32768f);
            // The predecessor of 0.5f preserves values immediately below a midpoint.
            // This is the scalar .NET away-from-zero bias, followed directly by integer truncation.
            Vector128<float> bias = Vector128.Create(0.49999997f);
#if NET9_0_OR_GREATER
            Vector128<float> biased = scaled + Vector128.CopySign(bias, scaled);
            // Finite checks and clamping prove |biased| <= 32769: NaN/overflow differences
            // of the native conversion are unreachable on every supported architecture.
            // Avoid the saturating converter's per-lane fallback in baseline NativeAOT code.
            Vector128<int> converted = Vector128.ConvertToInt32Native(biased);
#else
            // Copy just the sign bit of each sample to the positive bias. Clamping keeps
            // the conversion in range, so .NET 8 truncates to the same integer.
            Vector128<float> sign = scaled & Vector128.Create(int.MinValue).AsSingle();
            Vector128<int> converted = Vector128.ConvertToInt32(scaled + (bias | sign));
#endif
            return Vector128.Min(Vector128.Max(converted, Vector128.Create((int)short.MinValue)), Vector128.Create((int)short.MaxValue));
        }

#endif
        internal static void ValidateFinite(ReadOnlySpan<float> input)
        {
            int index = 0;
#if NET8_0_OR_GREATER
            if (Vector128.IsHardwareAccelerated)
            {
                ref float source = ref MemoryMarshal.GetReference(input);
                for (; index <= input.Length - 4; index += 4)
                {
                    RequireFinite(Vector128.LoadUnsafe(ref source, (nuint)index));
                }
            }

#endif
            for (; index < input.Length; index++)
            {
                RequireFinite(PortableLibraryCompat.ReadAt(input, index));
            }
        }

#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void RequireFinite(Vector128<float> value)
        {
            if (!Vector128.LessThanOrEqualAll(Vector128.Abs(value), Vector128.Create(float.MaxValue)))
            {
                throw new Mo3FormatException("decoded-pcm", "Decoder produced a non-finite PCM value.");
            }
        }

#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void RequireFinite(float value)
        {
            if (!float.IsFinite(value))
            {
                throw new Mo3FormatException("decoded-pcm", "Decoder produced a non-finite PCM value.");
            }
        }
    }
}
