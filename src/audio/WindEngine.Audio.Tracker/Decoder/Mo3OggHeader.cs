#nullable enable
using System;
using System.Buffers.Binary;

// Shared Ogg stream reconstruction adapted from OpenMPT 0.8.7 Load_mo3.cpp.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
// Copyright (c) 1997-2003 Olivier Lapicque. BSD-3-Clause;
// see licenses/components/Mo3/LICENSE.OpenMPT.txt.
namespace WindEngine.Audio.Tracker.Decoder
{
    internal static class Mo3OggHeader
    {
        public static ReadOnlyMemory<byte> Merge(ReadOnlyMemory<byte> source, int headerLength, ReadOnlyMemory<byte> payload)
        {
            if (headerLength <= 0 || headerLength > source.Length || payload.Length < 27)
            {
                throw new Mo3FormatException("vorbis-header", "Shared Ogg header or sample data is truncated.");
            }

            byte[] merged = new byte[checked(headerLength + payload.Length)];
            source.Span.Slice(0, headerLength).CopyTo(merged);
            payload.Span.CopyTo(merged.AsSpan(headerLength));
            uint serial = BinaryPrimitives.ReadUInt32LittleEndian(payload.Span.Slice(14));
            uint sequence = 0;
            RewritePages(merged.AsSpan(0, headerLength), serial, ref sequence);
            RewritePages(merged.AsSpan(headerLength), serial, ref sequence);
            return merged;
        }

        private static void RewritePages(Span<byte> data, uint serial, ref uint sequence)
        {
            uint? originalSerial = null;
            while (!data.IsEmpty)
            {
                if (data.Length < 27 || !data.Slice(0, 4).SequenceEqual("OggS"u8) || data[4] != 0 || data.Length < 27 + data[26])
                {
                    throw new Mo3FormatException("vorbis-header", "Invalid page in a shared Ogg stream.");
                }

                uint pageSerial = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(14));
                originalSerial ??= pageSerial;
                if (pageSerial != originalSerial)
                {
                    throw new Mo3FormatException("vorbis-header", "Multiplexed shared Ogg headers are unsupported.");
                }

                int size = 27 + data[26];
                for (int i = 0; i < data[26]; i++)
                {
                    size += data[27 + i];
                }

                if (size > data.Length)
                {
                    throw new Mo3FormatException("vorbis-header", "Truncated page in a shared Ogg stream.");
                }

                Span<byte> page = data.Slice(0, size);
                uint expectedCrc = BinaryPrimitives.ReadUInt32LittleEndian(page.Slice(22));
                page.Slice(22, 4).Clear();
                if (Crc(page) != expectedCrc)
                {
                    throw new Mo3FormatException("vorbis-header", "Invalid checksum in a shared Ogg stream.");
                }

                BinaryPrimitives.WriteUInt32LittleEndian(page.Slice(14), serial);
                BinaryPrimitives.WriteUInt32LittleEndian(page.Slice(18), sequence++);
                BinaryPrimitives.WriteUInt32LittleEndian(page.Slice(22), Crc(page));
                data = data.Slice(size);
            }
        }

        private static uint Crc(ReadOnlySpan<byte> data)
        {
            uint crc = 0;
            for (int i = 0; i < data.Length; i++)
            {
                byte value = PortableLibraryCompat.ReadAt(data, i);
                crc ^= (uint)value << 24;
                for (int bit = 0; bit < 8; bit++)
                {
                    crc = (crc << 1) ^ ((crc & 0x80000000u) != 0 ? 0x04C11DB7u : 0);
                }
            }

            return crc;
        }
    }
}
