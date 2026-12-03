using System;
using Fixture;

public static class Consumer
{
    public static int Main()
    {
        try
        {
            LinkedCall();
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine(error.GetType().FullName + " " + error.Message);
            return 1;
        }
    }

    public static void LinkedCall() => Console.WriteLine(new LinkedWidget(41).Read());
}
