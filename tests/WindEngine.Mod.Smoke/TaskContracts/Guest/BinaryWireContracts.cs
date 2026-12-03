using System.Globalization;
using System.Text;
using WindEngine.Mod;

public static class BinaryWireContracts
{
    private static string Label() => new string('x', 135) + "松🌿";

    [ModCallback("binary.write")]
    public static string Write()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.Unicode, true))
        {
            if (!ReferenceEquals(writer.BaseStream, stream))
            {
                throw new Exception("BaseStream identity");
            }

            writer.Write((byte)0xa5);
            writer.Write(-1000);
            writer.Write(-3.625d);
            writer.Write(1.25m);
            writer.Write(Label());
            int lane = 15;
            var frameText = new StringBuilder(8);
            frameText.Append(CultureInfo.InvariantCulture, $"id={lane,4:X2}");
            writer.Write(frameText.ToString());
            writer.Write7BitEncodedInt(945);
            writer.Write(new byte[] { 6, 7, 8 }, 1, 2);
            writer.Flush();
        }
        if (!stream.CanWrite)
        {
            throw new Exception("leaveOpen");
        }

        stream.WriteByte(0xff);
        return Convert.ToBase64String(stream.ToArray());
    }

    [ModCallback("binary.read")]
    public static int Read(string encoded)
    {
        var bytes = Convert.FromBase64String(encoded);
        using var stream = new MemoryStream(bytes, false);
        using (var reader = new BinaryReader(stream, Encoding.Unicode, false))
        {
            if (!ReferenceEquals(reader.BaseStream, stream) || reader.ReadByte() != 0xa5 || reader.ReadInt32() != -1000 ||
                reader.ReadDouble() != -3.625 || reader.ReadDecimal() != 1.25m || reader.ReadString() != Label() || reader.ReadString() != "id=  0F" ||
                reader.Read7BitEncodedInt() != 945)
            {
                throw new Exception("Wire decode");
            }

            var tail = reader.ReadBytes(20);
            if (tail.Length != 3 || tail[0] != 7 || tail[1] != 8 || tail[2] != 0xff)
            {
                throw new Exception("Short read");
            }

            try { _ = reader.ReadInt32(); throw new Exception("End of stream"); }
            catch (EndOfStreamException) { }
        }
        if (stream.CanRead)
        {
            throw new Exception("Owned stream stayed open");
        }

        using var malformed = new BinaryReader(new MemoryStream(new byte[] { 3, 65 }));
        try { malformed.ReadString(); throw new Exception("Truncated string"); }
        catch (EndOfStreamException) { }
        using var invalidLength = new BinaryReader(new MemoryStream(new byte[] { 0xff, 0xff, 0xff, 0xff, 0xff }));
        try { invalidLength.ReadString(); throw new Exception("Invalid length prefix"); }
        catch (FormatException) { }
        using var characters = new MemoryStream();
        using (var writer = new BinaryWriter(characters, Encoding.UTF8, true))
        {
            writer.Write(new char[] { '!', '木', 'a' }, 1, 2);
            writer.Write7BitEncodedInt64(long.MinValue);
        }
        characters.Position = 0;
        using var chars = new BinaryReader(characters, Encoding.UTF8, true);
        if (chars.PeekChar() != '木' || characters.Position != 0)
        {
            throw new Exception("Peek changed the stream position");
        }

        var target = new char[4];
        if (chars.Read(target, 1, 2) != 2 || target[1] != '木' || target[2] != 'a' || chars.Read7BitEncodedInt64() != long.MinValue)
        {
            throw new Exception("Character slice or signed 7-bit value");
        }

        return bytes.Length;
    }

    public static int ExceedWriteLimit()
    {
        using var stream = new MemoryStream();
        stream.Position = 999_999;
        using var writer = new BinaryWriter(stream);
        writer.Write(42);
        return 0;
    }

    public static int ExceedReadLimit()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write7BitEncodedInt(int.MaxValue);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        return reader.ReadString().Length;
    }
}
