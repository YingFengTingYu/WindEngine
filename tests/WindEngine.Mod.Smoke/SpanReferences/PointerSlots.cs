using System;

public static partial class SpanReferenceProbe
{
    public static unsafe void NativePointerSlots()
    {
        int* values = stackalloc int[3];
        values[0] = 10;
        values[1] = 20;
        values[2] = 30;

        int* cursor = values;
        Console.WriteLine(ExchangePointer(ref cursor, values + 1));
        Console.WriteLine(ReadPointer(ref cursor) == values + 1);
        Console.WriteLine(ExchangeArgument(cursor, values + 2));
        Console.WriteLine(*cursor);

        var field = new PointerField { Value = values + 2 };
        Console.WriteLine(ExchangePointer(ref field.Value, values));
        *ReadPointer(ref field.Value) = 42;
        Console.WriteLine(values[0]);
        Console.WriteLine(ExchangePointer(ref field.Value, null));
        Console.WriteLine(ReadPointer(ref field.Value) == null);
    }

    public static unsafe void ExpiredPointerSlotDefense()
    {
        EscapePointer(out int* cursor);
        Console.WriteLine(*ReadPointer(ref cursor));
    }

    private static unsafe int ExchangeArgument(int* pointer, int* next) => ExchangePointer(ref pointer, next) + *pointer;

    private static unsafe int ExchangePointer(ref int* pointer, int* next)
    {
        int* previous = pointer;
        pointer = next;
        return *previous;
    }

    private static unsafe int* ReadPointer(ref int* pointer) => pointer;

    private static unsafe void EscapePointer(out int* pointer)
    {
        int* values = stackalloc int[1];
        values[0] = 9;
        pointer = values;
    }

    private unsafe struct PointerField
    {
        public int* Value;
    }
}
