using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine
{
    public class Buffer
    {
        private const int BufferSize = 256;
        private static readonly byte[] buffer = new byte[BufferSize];
        public readonly MemoryStream InnerStream;
        public Buffer()
        {
            this.InnerStream = new MemoryStream();
        }

        public Buffer(MemoryStream stream)
        {
            this.InnerStream = stream;
        }

        public Buffer(byte[] buffer)
        {
            this.InnerStream = new MemoryStream(buffer);
        }

        public bool ReadBoolean()
        {
            this.InnerStream.ReadExactly(buffer, 0, 1);
            return (buffer[0] & 1) != 0;
        }

        public void WriteBoolean(bool value)
        {
            buffer[0] = value ? (byte)1 : (byte)0;
            this.InnerStream.Write(buffer, 0, 1);
        }

        public sbyte ReadInt8()
        {
            this.InnerStream.ReadExactly(buffer, 0, 1);
            return (sbyte)buffer[0];
        }

        public void WriteInt8(sbyte value)
        {
            buffer[0] = (byte)value;
            this.InnerStream.Write(buffer, 0, 1);
        }

        public byte ReadUInt8()
        {
            this.InnerStream.ReadExactly(buffer, 0, 1);
            return buffer[0];
        }

        public void WriteUInt8(byte value)
        {
            buffer[0] = value;
            this.InnerStream.Write(buffer, 0, 1);
        }

        public short ReadInt16LE()
        {
            this.InnerStream.ReadExactly(buffer, 0, 2);
            return BinaryPrimitives.ReadInt16LittleEndian(buffer);
        }

        public void WriteInt16LE(short value)
        {
            BinaryPrimitives.WriteInt16LittleEndian(buffer, value);
            this.InnerStream.Write(buffer, 0, 2);
        }

        public ushort ReadUInt16LE()
        {
            this.InnerStream.ReadExactly(buffer, 0, 2);
            return BinaryPrimitives.ReadUInt16LittleEndian(buffer);
        }

        public void WriteUInt16LE(ushort value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(buffer, value);
            this.InnerStream.Write(buffer, 0, 2);
        }

        public int ReadInt32LE()
        {
            this.InnerStream.ReadExactly(buffer, 0, 4);
            return BinaryPrimitives.ReadInt32LittleEndian(buffer);
        }

        public void WriteInt32LE(int value)
        {
            BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
            this.InnerStream.Write(buffer, 0, 4);
        }

        public uint ReadUInt32LE()
        {
            this.InnerStream.ReadExactly(buffer, 0, 4);
            return BinaryPrimitives.ReadUInt32LittleEndian(buffer);
        }

        public void WriteUInt32LE(uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
            this.InnerStream.Write(buffer, 0, 4);
        }

        public long ReadInt64LE()
        {
            this.InnerStream.ReadExactly(buffer, 0, 8);
            return BinaryPrimitives.ReadInt64LittleEndian(buffer);
        }

        public void WriteInt64LE(long value)
        {
            BinaryPrimitives.WriteInt64LittleEndian(buffer, value);
            this.InnerStream.Write(buffer, 0, 8);
        }

        public ulong ReadUInt64LE()
        {
            this.InnerStream.ReadExactly(buffer, 0, 8);
            return BinaryPrimitives.ReadUInt64LittleEndian(buffer);
        }

        public void WriteUInt64LE(ulong value)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(buffer, value);
            this.InnerStream.Write(buffer, 0, 8);
        }

        public float ReadFloat32LE()
        {
            this.InnerStream.ReadExactly(buffer, 0, 4);
            return BinaryPrimitives.ReadSingleLittleEndian(buffer);
        }

        public void WriteFloat32LE(float value)
        {
            BinaryPrimitives.WriteSingleLittleEndian(buffer, value);
            this.InnerStream.Write(buffer, 0, 4);
        }

        public double ReadFloat64LE()
        {
            this.InnerStream.ReadExactly(buffer, 0, 8);
            return BinaryPrimitives.ReadDoubleLittleEndian(buffer);
        }

        public void WriteFloat64LE(double value)
        {
            BinaryPrimitives.WriteDoubleLittleEndian(buffer, value);
            this.InnerStream.Write(buffer, 0, 8);
        }

        public string ReadString()
        {
            return ReadString(Encoding.Unicode);
        }

        public string ReadUtf8String()
        {
            return ReadString(Encoding.UTF8);
        }

        private string ReadString(Encoding encoding)
        {
            int size = ReadInt32LE();
            if (size < 0)
            {
                return null;
            }

            if (size == 0)
            {
                return string.Empty;
            }

            if (size > ushort.MaxValue)
            {
                throw new InvalidDataException("String can not be longer than 65535");
            }

            if (size <= BufferSize)
            {
                this.InnerStream.ReadExactly(buffer, 0, size);
                return encoding.GetString(buffer, 0, size);
            }

            byte[] stringBuffer = null;
            try
            {
                stringBuffer = ArrayPool<byte>.Shared.Rent(size);
                this.InnerStream.ReadExactly(stringBuffer, 0, size);
                return encoding.GetString(stringBuffer, 0, size);
            }
            finally
            {
                if (stringBuffer != null)
                {
                    ArrayPool<byte>.Shared.Return(stringBuffer);
                }
            }
        }

        public void WriteString(string value)
        {
            WriteString(value, Encoding.Unicode);
        }

        public void WriteUtf8String(string value)
        {
            WriteString(value, Encoding.UTF8);
        }

        private void WriteString(string value, Encoding encoding)
        {
            if (value == null)
            {
                WriteInt32LE(-1);
                return;
            }

            if (value.Length <= 0)
            {
                WriteInt32LE(0);
                return;
            }

            int maxBytes = encoding.GetMaxByteCount(value.Length);
            if (maxBytes <= BufferSize - 4)
            {
                int size = encoding.GetBytes(value, 0, value.Length, buffer, 4);
                WriteInt32LE(size);
                this.InnerStream.Write(buffer, 4, size);
                return;
            }

            byte[] stringBuffer = null;
            try
            {
                stringBuffer = ArrayPool<byte>.Shared.Rent(maxBytes);
                int size = encoding.GetBytes(value, 0, value.Length, stringBuffer, 0);
                WriteInt32LE(size);
                this.InnerStream.Write(stringBuffer, 0, size);
            }
            finally
            {
                if (stringBuffer != null)
                {
                    ArrayPool<byte>.Shared.Return(stringBuffer);
                }
            }
        }

        public void ReadBytes(ref byte data, int length)
        {
            this.InnerStream.Read(MemoryMarshal.CreateSpan(ref data, length));
        }

        public void WriteBytes(ref readonly byte data, int length)
        {
            this.InnerStream.Write(MemoryMarshal.CreateReadOnlySpan(in data, length));
        }
    }
}
