public static class PortableReplay
{
    public static void Observe()
    {
        Console.WriteLine("linked=" + Guest.Linked());
        Console.WriteLine("sorted=" + Guest.Sorted());
        Console.WriteLine("linked-reflect=" + Guest.LinkedReflection());
        Console.WriteLine("sorted-reflect=" + Guest.SortedReflection());
        Console.WriteLine("linked-activate=" + Guest.LinkedActivate());
        Console.WriteLine("sorted-activate=" + Guest.SortedActivate());
        Console.WriteLine("linked-activate-args=" + Guest.LinkedActivateArguments());
        Console.WriteLine("sorted-activate-args=" + Guest.SortedActivateArguments());
        Console.WriteLine("body=" + Guest.HasBody());
        Console.WriteLine("array-search=" + Guest.ArraySearch());
    }
}
