using System.Runtime.InteropServices;
using System.Text;

public static class LayoutOracle
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(Observe): Observe(); break;
            case nameof(FixedValues): FixedValues(); break;
            case nameof(DecimalRaw): DecimalRaw(); break;
            default: throw new ArgumentException(nameof(args));
        }
    }

    public static void Observe()
    {
        Observe("Mixed tuple", ((byte)11, 12L, (byte)13), 11, 12, 13);
        Observe("Nested tuple", ((byte)31, ((byte)32, 33L), (byte)34), 31, 32, 33, 34);
        Observe("Eight-element tuple", ((byte)51, 52L, (byte)53, 54L, (byte)55, 56L, (byte)57, 58L), 51, 52, 53, 54, 55, 56, 57, 58);
        var sample = new DateTimeOffset(45_000_000_000L, new TimeSpan(1, 0, 0));
        Observe("DateTimeOffset", sample, 60, 26, 113, 24, 2);
        Observe("Nested DateTimeOffset", new DateEnvelope { Head = 11, Date = sample, Tail = 77 }, 11, 60, 26, 113, 24, 2, 77);
    }

    private static void Observe<T>(string name, T value, params byte[] markers) where T : struct
    {
        T[] values = [value];
        ReadOnlySpan<byte> bytes = MemoryMarshal.Cast<T, byte>((ReadOnlySpan<T>)values);
        var line = name + " | " + bytes.Length;
        foreach (byte marker in markers)
        {
            int index = 0;
            while (index < bytes.Length && bytes[index] != marker) index++;
            Require(index < bytes.Length, "byte marker missing from managed layout");
            line += " | " + marker + " at " + index;
        }
        Console.WriteLine(line);
    }

    public static void FixedValues()
    {
        FixedEnvelope[] values =
        [
            new()
            {
                Head = 11,
                Nested = new FixedFields
                {
                    Position = new Index(37, fromEnd: true),
                    Bounds = new Range(new Index(3), new Index(61)),
                    Symbol = new Rune(0x1F603)
                },
                Tail = 77
            }
        ];
        Span<byte> bytes = MemoryMarshal.Cast<FixedEnvelope, byte>(values.AsSpan());
        Require(bytes.Length == 24 && bytes[0] == 11 && bytes[20] == 77, "nested layout extent and alignment");
        Span<int> fields = MemoryMarshal.Cast<byte, int>(bytes.Slice(4, 16));
        Require(fields[0] == ~37 && fields[1] == 3 && fields[2] == 61 && fields[3] == 0x1F603, "raw Index, Range and Rune bytes");
        bytes[1] = 0xAA;
        fields[0] = ~39;
        fields[1] = ~2;
        fields[3] = 0x1F600;
        Require(values[0].Nested.Position.IsFromEnd && values[0].Nested.Position.Value == 39, "Index write-through");
        Require(values[0].Nested.Bounds.Start.IsFromEnd && values[0].Nested.Bounds.Start.Value == 2, "Range write-through");
        Require(values[0].Nested.Symbol.Value == 0x1F600, "Rune write-through");
        values[0].Nested.Bounds = new Range(new Index(8), new Index(9, fromEnd: true));
        values[0].Nested.Symbol = new Rune('Q');
        Require(fields[1] == 8 && fields[2] == ~9 && fields[3] == 'Q' && bytes[1] == 0xAA, "nested field updates preserve neighboring bytes and padding");
        ReadOnlySpan<FixedEnvelope> view = MemoryMarshal.Cast<byte, FixedEnvelope>((ReadOnlySpan<byte>)bytes);
        Require(view.Length == 1 && view[0].Nested.Bounds.End.Value == 9 && view[0].Nested.Symbol.Value == 'Q', "read-only nested cast aliases the updated storage");
        Console.WriteLine("pass:FixedValues");
    }

    public static void DecimalRaw()
    {
        decimal[] values = [1m];
        Span<byte> bytes = MemoryMarshal.Cast<decimal, byte>(values.AsSpan());
        Require(bytes.Length == 16 && bytes[8] == 1, "decimal low-word layout");
        bytes[0] = 0x11;
        bytes[8] = 2;
        Require(bytes[0] == 0x11 && bytes[8] == 2, "intermediate raw flag bytes");
        bytes[0] = 0;
        Require(values[0] == 2m, "decimal storage aliases the byte view");
        Console.WriteLine("pass:DecimalRaw");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private struct DateEnvelope
    {
        public byte Head;
        public DateTimeOffset Date;
        public byte Tail;
    }

    private struct FixedFields
    {
        public Index Position;
        public Range Bounds;
        public Rune Symbol;
    }

    private struct FixedEnvelope
    {
        public byte Head;
        public FixedFields Nested;
        public byte Tail;
    }
}
