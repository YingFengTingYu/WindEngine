using System.Runtime.CompilerServices;

public static partial class TupleExtensionContracts
{
    public static void StructCopies()
    {
        var reference = new Tuple<Cell, string, int, int, int, int, int, Tuple<Cell>>(
            new Cell(1), "tag", 3, 4, 5, 6, 7, new Tuple<Cell>(new Cell(8)));
        var value = TupleExtensions.ToValueTuple(reference);
        value.Item1.Number = 11;
        value.Rest.Item1.Number = 18;
        Console.WriteLine(reference.Item1.Number);
        Console.WriteLine(reference.Rest.Item1.Number);
        Console.WriteLine(value.Item1.Number);
        Console.WriteLine(value.Rest.Item1.Number);

        var converted = TupleExtensions.ToTuple(value);
        value.Item1.Number = 21;
        value.Rest.Item1.Number = 28;
        Console.WriteLine(converted.Item1.Number);
        Console.WriteLine(converted.Rest.Item1.Number);
        Console.WriteLine(value.Item1.Number);
        Console.WriteLine(value.Rest.Item1.Number);

        TupleExtensions.Deconstruct(converted, out Cell first, out string text, out _, out _, out _, out _, out _, out Cell last);
        first.Number = 31;
        last.Number = 38;
        Console.WriteLine(text);
        Console.WriteLine(converted.Item1.Number);
        Console.WriteLine(converted.Rest.Item1.Number);
        Console.WriteLine(first.Number);
        Console.WriteLine(last.Number);
    }

    public static void SubclassIndexers()
    {
        Tuple<int, int, int, int, int, int, int, Tuple<int>> tuple = new DerivedTuple();
        var alternate = (ITuple)tuple;
        var alternateRest = (ITuple)tuple.Rest;
        Console.WriteLine(alternate.Length);
        Console.WriteLine((int)alternate[0]!);
        Console.WriteLine(alternateRest.Length);
        Console.WriteLine((int)alternateRest[0]!);
        TupleExtensions.Deconstruct(tuple, out int first, out _, out _, out _, out _, out _, out int seventh, out int eighth);
        Console.WriteLine(first);
        Console.WriteLine(seventh);
        Console.WriteLine(eighth);
        var value = TupleExtensions.ToValueTuple(tuple);
        Console.WriteLine(value.Item1);
        Console.WriteLine(value.Item7);
        Console.WriteLine(value.Rest.Item1);
    }

    public static void AliasedOutputs()
    {
        var tuple = new Tuple<int, int, int, int, int, int, int, Tuple<int, int, int, int, int, int, int, Tuple<int, int>>>(
            1, 2, 3, 4, 5, 6, 7,
            new Tuple<int, int, int, int, int, int, int, Tuple<int, int>>(8, 9, 10, 11, 12, 13, 14, new Tuple<int, int>(15, 16)));
        int firstGroup;
        int secondGroup;
        int acrossRests;
        TupleExtensions.Deconstruct(tuple,
            out acrossRests, out firstGroup, out firstGroup, out firstGroup, out firstGroup, out firstGroup, out firstGroup,
            out acrossRests, out secondGroup, out secondGroup, out secondGroup, out secondGroup, out secondGroup, out secondGroup,
            out acrossRests, out acrossRests);
        Console.WriteLine(firstGroup);
        Console.WriteLine(secondGroup);
        Console.WriteLine(acrossRests);
    }

    public static void NullSources()
    {
        Tuple<int, int, int, int, int, int, int, Tuple<int>> missing = null!;
        int item = 47;
        try
        {
            TupleExtensions.Deconstruct(missing, out item, out item, out item, out item, out item, out item, out item, out item);
            Console.WriteLine("Deconstruct returned");
        }
        catch (NullReferenceException)
        {
            Console.WriteLine("Deconstruct NullReferenceException");
        }
        Console.WriteLine(item);

        try
        {
            _ = TupleExtensions.ToValueTuple(missing);
            Console.WriteLine("ToValueTuple returned");
        }
        catch (NullReferenceException)
        {
            Console.WriteLine("ToValueTuple NullReferenceException");
        }
    }

    private struct Cell(int number)
    {
        public int Number = number;
    }

    private sealed class DerivedTail() : Tuple<int>(8), ITuple
    {
        int ITuple.Length => 4;
        object ITuple.this[int index] => -800 - index;
    }

    private sealed class DerivedTuple() : Tuple<int, int, int, int, int, int, int, Tuple<int>>(
        1, 2, 3, 4, 5, 6, 7, new DerivedTail()), ITuple
    {
        int ITuple.Length => 3;
        object ITuple.this[int index] => -100 - index;
    }
}
