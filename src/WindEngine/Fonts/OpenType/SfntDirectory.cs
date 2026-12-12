using System.Buffers.Binary;

namespace WindEngine.Fonts.OpenType
{
    internal static class SfntDirectory
    {
        internal static int ValidateFont(ReadOnlySpan<byte> bytes, int faceIndex)
        {
            // 在调用指针接口前检查 SFNT 的表目录与文件范围。
            if (bytes.Length < 12 || bytes.Length > 64 * 1024 * 1024)
            {
                throw new InvalidDataException("Invalid font file size.");
            }

            int faceOffset = 0;
            uint signature = BinaryPrimitives.ReadUInt32BigEndian(bytes);
            if (signature == 0x74746366)
            {
                uint faceCount = BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]);
                if (faceCount == 0 || faceCount > 256 || 12UL + faceCount * 4UL > (ulong)bytes.Length)
                {
                    throw new InvalidDataException("Invalid TTC face directory.");
                }

                if ((uint)faceIndex >= faceCount)
                {
                    throw new ArgumentOutOfRangeException(nameof(faceIndex));
                }

                uint offset = BinaryPrimitives.ReadUInt32BigEndian(bytes[(12 + faceIndex * 4)..]);
                if ((ulong)offset + 12 > (ulong)bytes.Length)
                {
                    throw new InvalidDataException("Invalid TTC face offset.");
                }

                faceOffset = (int)offset;
                signature = BinaryPrimitives.ReadUInt32BigEndian(bytes[faceOffset..]);
            }
            else if (faceIndex != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(faceIndex));
            }

            if (signature != 0x00010000 && signature != 0x4F54544F && signature != 0x74727565)
            {
                throw new InvalidDataException("Expected an SFNT TrueType/OpenType font.");
            }

            int count = BinaryPrimitives.ReadUInt16BigEndian(bytes[(faceOffset + 4)..]);
            if (count == 0 || faceOffset + 12 + count * 16 > bytes.Length)
            {
                throw new InvalidDataException("Invalid font table directory.");
            }

            for (int i = 0; i < count; i++)
            {
                ReadOnlySpan<byte> entry = bytes.Slice(faceOffset + 12 + i * 16, 16);
                uint offset = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
                uint length = BinaryPrimitives.ReadUInt32BigEndian(entry[12..]);
                if ((ulong)offset + length > (ulong)bytes.Length)
                {
                    throw new InvalidDataException("Font table is outside the file.");
                }
            }

            return faceOffset;
        }
    }
}
