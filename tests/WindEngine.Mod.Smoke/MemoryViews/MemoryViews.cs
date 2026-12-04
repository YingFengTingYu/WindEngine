public static partial class MemoryViews
{
    private static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(CastWritable): CastWritable(); break;
            case nameof(CastReadOnly): CastReadOnly(); break;
            case nameof(CastNested): CastNested(); break;
            case nameof(CastPaddedStruct): CastPaddedStruct(); break;
            case nameof(CastRejectsReferences): CastRejectsReferences(); break;
            case nameof(CastTupleFieldAliases): CastTupleFieldAliases(); break;
            case nameof(CastNullableTupleFields): CastNullableTupleFields(); break;
            case nameof(CastStackAndEmpty): CastStackAndEmpty(); break;
            case nameof(CastAfterCollection): CastAfterCollection(); break;
            case nameof(CastGuid): CastGuid(); break;
            case nameof(CastDateTime): CastDateTime(); break;
            case nameof(CastTimeSpan): CastTimeSpan(); break;
            case nameof(ArrayBackedIntegers): ArrayBackedIntegers(); break;
            case nameof(ArrayBackedReferences): ArrayBackedReferences(); break;
            case nameof(ArrayBackedStructs): ArrayBackedStructs(); break;
            case nameof(CovariantArrays): CovariantArrays(); break;
            case nameof(PrimitiveArrayAliases): PrimitiveArrayAliases(); break;
            case nameof(StringBackedCharacters): StringBackedCharacters(); break;
            case nameof(MemoryRanges): MemoryRanges(); break;
            case nameof(MemoryDefaults): MemoryDefaults(); break;
            case nameof(MemoryBounds): MemoryBounds(); break;
            case nameof(MemoryCopy): MemoryCopy(); break;
            case nameof(MemoryEquality): MemoryEquality(); break;
            case nameof(MemoryAfterCollection): MemoryAfterCollection(); break;
            case nameof(MemoryAfterAwait): MemoryAfterAwait(); break;
            case nameof(ByteMemoryControl): ByteMemoryControl(); break;
            case nameof(ByteSpanControl): ByteSpanControl(); break;
            case nameof(SpanSearchIndices): SpanSearchIndices(); break;
            case nameof(SpanTrimAliases): SpanTrimAliases(); break;
            case nameof(SpanEqualityDirection): SpanEqualityDirection(); break;
            case nameof(NativeIntegerLimits): NativeIntegerLimits(); break;
            case nameof(SpanArrayRanges): SpanArrayRanges(); break;
            case nameof(NumericFormatProviders): NumericFormatProviders(); break;
            default: throw new ArgumentException(args[0]);
        }
    }

    private static void Require(bool condition, string assertion)
    {
        if (!condition)
        {
            throw new InvalidOperationException(assertion);
        }
    }

    private static TException Expect<TException>(Action call, string assertion) where TException : Exception
    {
        try
        {
            call();
        }
        catch (TException error)
        {
            Require(error.GetType() == typeof(TException), assertion);
            return error;
        }
        throw new InvalidOperationException(assertion);
    }

    public static void ByteMemoryControl()
    {
        byte[] input = [1, 2, 3];
        Memory<byte> writable = new(input, 1, 2);
        ReadOnlyMemory<byte> view = writable.Slice(1);
        writable.Span[1] = 5;
        Require(view.Length == 1 && view.Span[0] == 5 && input[2] == 5, "byte memory aliases array");
        Console.WriteLine("pass:ByteMemoryControl");
    }

    public static void ByteSpanControl()
    {
        byte[] input = [1, 2, 3];
        Span<byte> writable = input.AsSpan(1);
        ReadOnlySpan<byte> view = writable.Slice(1);
        writable[1] = 5;
        Require(view.Length == 1 && view[0] == 5 && input[2] == 5, "byte span aliases array");
        Console.WriteLine("pass:ByteSpanControl");
    }
}
