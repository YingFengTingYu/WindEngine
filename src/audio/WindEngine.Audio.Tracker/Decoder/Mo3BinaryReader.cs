#nullable enable
using System;
// MO3 LZ and delta algorithms adapted from OpenMPT 0.8.7 Load_mo3.cpp.
// Copyright (c) 2004-2026, OpenMPT Project Developers and Contributors.
// Copyright (c) 1997-2003, Olivier Lapicque.
// BSD-3-Clause; see licenses/components/Mo3/LICENSE.OpenMPT.txt.
using System.Buffers.Binary;
using System.Text;

namespace WindEngine.Audio.Tracker.Decoder
{
    internal sealed class Mo3BinaryReader
    {
        private readonly ReadOnlyMemory<byte> data;
        public int Position { get; private set; }
        public int Remaining => this.data.Length - Position;

        public Mo3BinaryReader(ReadOnlyMemory<byte> data) => this.data = data;
        public byte Byte()
        {
            Require(1);
            return PortableLibraryCompat.ReadAt(this.data.Span, Position++);
        }

        public sbyte SignedByte() => unchecked((sbyte)Byte());
        public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Read(2).Span);
        public short Int16() => unchecked((short)UInt16());
        public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Read(4).Span);
        public int Int32() => unchecked((int)UInt32());
        public ReadOnlyMemory<byte> Read(int count)
        {
            Require(count);
            ReadOnlyMemory<byte> result = this.data.Slice(Position, count);
            Position += count;
            return result;
        }

        public string NullString()
        {
            int length = this.data.Span.Slice(Position).IndexOf((byte)0);
            if (length < 0 || length > 4096)
            {
                throw new Mo3FormatException("string", $"Unterminated or excessive string at music offset {Position}.");
            }

            // The bundled modules contain ASCII. Preserve byte values for other legacy names.
            string result = PortableLibraryCompat.Latin1.GetString(Read(length).Span);
            Byte();
            return result;
        }

        private void Require(int count)
        {
            if (count < 0 || count > Remaining)
            {
                throw new Mo3FormatException("truncated", $"Need {count} bytes at offset {Position}; {Remaining} remain.");
            }
        }
    }

    internal sealed class Mo3ControlBits
    {
        private readonly Mo3BinaryReader reader;
        private int data;
        public Mo3ControlBits(Mo3BinaryReader reader) => this.reader = reader;
        public int Read()
        {
            this.data <<= 1;
            int carry = this.data >> 8;
            this.data &= 255;
            if (this.data == 0)
            {
                this.data = (this.reader.Byte() << 1) | 1;
                carry = this.data >> 8;
                this.data &= 255;
            }

            return carry;
        }

        public int DecodeLength(int initial)
        {
            long value = initial + 1L;
            do
            {
                value = (value << 1) + Read();
                if (value > int.MaxValue)
                {
                    throw new Mo3FormatException("lz-length", "Compressed length overflows a signed 32-bit integer.");
                }
            }
            while (Read() != 0);
            return (int)value;
        }
    }

    internal static class Mo3MusicDecompressor
    {
        public static byte[] Unpack(Mo3BinaryReader source, int length)
        {
            byte[] output = new byte[length];
            output[0] = source.Byte();
            int position = 1;
            int offset = 0;
            Mo3ControlBits bits = new(source);
            while (position < output.Length)
            {
                if (bits.Read() == 0)
                {
                    output[position++] = source.Byte();
                    continue;
                }

                int count = bits.DecodeLength(0) - 3;
                int adjustment = 0;
                if (count < 0)
                {
                    count++;
                }
                else
                {
                    if (count > (int.MaxValue >> 8))
                    {
                        throw new Mo3FormatException("lz-offset", "Compressed back-reference overflows.");
                    }

                    offset = ~((count << 8) | source.Byte());
                    count = 0;
                    adjustment = 1 + (offset < -1280 ? 1 : 0) + (offset < -32000 ? 1 : 0);
                }

                if (offset >= 0 || offset < -position)
                {
                    throw new Mo3FormatException("lz-offset", $"Invalid back-reference {offset} at output offset {position}.");
                }

                count = (count << 1) + bits.Read();
                count = (count << 1) + bits.Read();
                if (count == 0)
                {
                    count = bits.DecodeLength(0);
                    if (count > int.MaxValue - 5)
                    {
                        throw new Mo3FormatException("lz-length", "Compressed copy length overflows.");
                    }

                    count += 2;
                }

                count += adjustment;
                if (count <= 0 || count > output.Length - position)
                {
                    throw new Mo3FormatException("lz-length", $"Invalid copy length {count} at output offset {position}.");
                }

                int end = position + count;
                while (position < end)
                {
                    output[position] = output[position + offset];
                    position++;
                }
            }

            return output;
        }
    }
}
