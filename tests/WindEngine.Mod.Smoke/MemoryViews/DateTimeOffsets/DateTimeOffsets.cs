using System.Buffers.Binary;
using System.Runtime.InteropServices;

public static class DateTimeOffsets
{
    private const long InitialUtcTicks = 0x0123456781234567L;
    private const int InitialOffsetMinutes = 321;
    private const byte Head = 0xB4;
    private const byte Category = 0xC5;
    private const byte Tail = 0xD6;

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(SemanticAliasing): SemanticAliasing(); break;
            case nameof(DefaultLayout): DefaultLayout(); break;
            default: throw new ArgumentException(nameof(args));
        }
    }

    public static void SemanticAliasing()
    {
        DateTimeOffset[] values = [At(InitialUtcTicks, InitialOffsetMinutes)];
        Span<byte> bytes = MemoryMarshal.Cast<DateTimeOffset, byte>(values.AsSpan());
        var layout = LocateFields(bytes);
        int datePadding = FindPadding(bytes.Length, layout.Utc, layout.Offset);
        if (datePadding >= 0) bytes[datePadding] = 0xEA;

        BinaryPrimitives.WriteInt64LittleEndian(bytes.Slice(layout.Utc, sizeof(long)), InitialUtcTicks + 1);
        RequireDate(values[0], InitialUtcTicks + 1, InitialOffsetMinutes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.Slice(layout.Offset, sizeof(int)), InitialOffsetMinutes + 2);
        RequireDate(values[0], InitialUtcTicks + 1, InitialOffsetMinutes + 2);
        if (datePadding >= 0) Require(bytes[datePadding] == 0xEA, "writes preserve DateTimeOffset padding");

        Span<DateTimeOffset> castBack = MemoryMarshal.Cast<byte, DateTimeOffset>(bytes);
        ReadOnlySpan<DateTimeOffset> readOnly = MemoryMarshal.Cast<byte, DateTimeOffset>((ReadOnlySpan<byte>)bytes);
        castBack[0] = At(InitialUtcTicks + 3, InitialOffsetMinutes + 4);
        RequireDate(values[0], InitialUtcTicks + 3, InitialOffsetMinutes + 4);
        RequireDate(readOnly[0], InitialUtcTicks + 3, InitialOffsetMinutes + 4);
        values[0] = At(InitialUtcTicks + 5, InitialOffsetMinutes + 6);
        RequireDate(castBack[0], InitialUtcTicks + 5, InitialOffsetMinutes + 6);
        RequireRaw(bytes, layout.Utc, layout.Offset, InitialUtcTicks + 5, InitialOffsetMinutes + 6);

        Envelope[] envelopes = [NewEnvelope()];
        Span<byte> envelopeBytes = MemoryMarshal.Cast<Envelope, byte>(envelopes.AsSpan());
        var nested = LocateFields(envelopeBytes);
        int start = nested.Utc - layout.Utc;
        Require(start >= 0 && nested.Offset - layout.Offset == start, "nested layout uses the same field offsets");
        int category = FindByte(envelopeBytes, Category);
        int tail = FindByte(envelopeBytes, Tail);
        Require(FindByte(envelopeBytes, Head) == 0 && category < start && tail >= start + bytes.Length, "nested extent and field order");

        int nestedPadding = category + 1;
        if (nestedPadding < start) envelopeBytes[nestedPadding] = 0xEB;
        BinaryPrimitives.WriteInt64LittleEndian(envelopeBytes.Slice(nested.Utc, sizeof(long)), InitialUtcTicks + 1);
        BinaryPrimitives.WriteInt32LittleEndian(envelopeBytes.Slice(nested.Offset, sizeof(int)), InitialOffsetMinutes + 2);
        RequireDate(envelopes[0].Record.Value, InitialUtcTicks + 1, InitialOffsetMinutes + 2);
        envelopes[0].Record.Value = At(InitialUtcTicks + 7, InitialOffsetMinutes + 8);
        RequireRaw(envelopeBytes, nested.Utc, nested.Offset, InitialUtcTicks + 7, InitialOffsetMinutes + 8);
        Require(envelopeBytes[0] == Head && envelopeBytes[category] == Category && envelopeBytes[tail] == Tail, "typed replacement preserves neighboring fields");
        if (nestedPadding < start) Require(envelopeBytes[nestedPadding] == 0xEB, "typed replacement preserves nested padding");

        ReadOnlySpan<Envelope> nestedView = MemoryMarshal.Cast<byte, Envelope>((ReadOnlySpan<byte>)envelopeBytes);
        RequireDate(nestedView[0].Record.Value, InitialUtcTicks + 7, InitialOffsetMinutes + 8);
        Console.WriteLine("pass:SemanticAliasing");
    }

    public static void DefaultLayout()
    {
        DateTimeOffset[] values = [At(InitialUtcTicks, InitialOffsetMinutes)];
        ReadOnlySpan<byte> bytes = MemoryMarshal.Cast<DateTimeOffset, byte>((ReadOnlySpan<DateTimeOffset>)values);
        var layout = LocateFields(bytes);
        Console.WriteLine($"DateTimeOffset | {bytes.Length} | UTC ticks at {layout.Utc} | offset minutes at {layout.Offset}");

        Envelope[] envelopes = [NewEnvelope()];
        ReadOnlySpan<byte> nestedBytes = MemoryMarshal.Cast<Envelope, byte>((ReadOnlySpan<Envelope>)envelopes);
        var nested = LocateFields(nestedBytes);
        Console.WriteLine($"Nested | {nestedBytes.Length} | UTC ticks at {nested.Utc} | offset minutes at {nested.Offset} | category at {FindByte(nestedBytes, Category)} | tail at {FindByte(nestedBytes, Tail)}");
    }

    private static DateTimeOffset At(long utc, int offset) =>
        new(utc + offset * TimeSpan.TicksPerMinute, new TimeSpan((long)offset * TimeSpan.TicksPerMinute));

    private static Envelope NewEnvelope() => new()
    {
        Head = Head,
        Record = new Stamp { Category = Category, Value = At(InitialUtcTicks, InitialOffsetMinutes) },
        Tail = Tail
    };

    private static (int Utc, int Offset) LocateFields(ReadOnlySpan<byte> bytes)
    {
        int utc = -1, offset = -1;
        for (int i = 0; i < bytes.Length; i++)
        {
            if (i <= bytes.Length - sizeof(long) && BinaryPrimitives.ReadInt64LittleEndian(bytes.Slice(i, sizeof(long))) == InitialUtcTicks)
            {
                Require(utc < 0, "UTC ticks marker must be unique");
                utc = i;
            }
            if (i <= bytes.Length - sizeof(int) && BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(i, sizeof(int))) == InitialOffsetMinutes)
            {
                Require(offset < 0, "offset marker must be unique");
                offset = i;
            }
        }
        Require(utc >= 0 && offset >= 0 && (utc + sizeof(long) <= offset || offset + sizeof(int) <= utc), "date field markers must be present and distinct");
        return (utc, offset);
    }

    private static int FindByte(ReadOnlySpan<byte> bytes, byte marker)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == marker) return i;
        }
        throw new InvalidOperationException("Nested field marker was not found.");
    }

    private static int FindPadding(int length, int utc, int offset)
    {
        for (int i = 0; i < length; i++)
        {
            if ((i < utc || i >= utc + sizeof(long)) && (i < offset || i >= offset + sizeof(int))) return i;
        }
        return -1;
    }

    private static void RequireDate(DateTimeOffset value, long utc, int offset)
    {
        long offsetTicks = (long)offset * TimeSpan.TicksPerMinute;
        if (value.UtcTicks != utc || value.Offset.Ticks != offsetTicks || value.Ticks != utc + offsetTicks)
        {
            throw new InvalidOperationException($"UTC ticks {value.UtcTicks}/{utc}, offset ticks {value.Offset.Ticks}/{offsetTicks}, local ticks {value.Ticks}/{utc + offsetTicks}.");
        }
    }

    private static void RequireRaw(ReadOnlySpan<byte> bytes, int utcPosition, int offsetPosition, long utc, int offset)
    {
        Require(BinaryPrimitives.ReadInt64LittleEndian(bytes.Slice(utcPosition, sizeof(long))) == utc &&
            BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(offsetPosition, sizeof(int))) == offset, "raw UTC ticks and offset");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private struct Stamp
    {
        public byte Category;
        public DateTimeOffset Value;
    }

    private struct Envelope
    {
        public byte Head;
        public Stamp Record;
        public byte Tail;
    }
}
