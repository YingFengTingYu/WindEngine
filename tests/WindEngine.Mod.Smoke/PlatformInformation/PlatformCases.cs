using System.Runtime.InteropServices;

public static class PlatformCases
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(Values): Values(); break;
            case nameof(Host): Host(); break;
            default: throw new ArgumentException("Unknown platform case.");
        }
    }

    public static void Values()
    {
        OSPlatform windows = OSPlatform.Windows;
        OSPlatform same = OSPlatform.Create(windows.ToString());
        OSPlatform lowercase = OSPlatform.Create("windows");
        OSPlatform empty = default;
        var array = new OSPlatform[1];
        object boxed = windows;

        Console.WriteLine(windows.ToString());
        Console.WriteLine(OSPlatform.Linux.ToString());
        Console.WriteLine(OSPlatform.OSX.ToString());
        Console.WriteLine(OSPlatform.FreeBSD.ToString());
        Console.WriteLine(windows == same);
        Console.WriteLine(windows != lowercase);
        Console.WriteLine(windows.Equals(same));
        Console.WriteLine(windows.Equals(boxed));
        Console.WriteLine(windows.Equals((object)"WINDOWS"));
        Console.WriteLine(windows.Equals((object)null));
        Console.WriteLine(windows.GetHashCode() == same.GetHashCode());
        Console.WriteLine(((OSPlatform)boxed).Equals(windows));
        Console.WriteLine(boxed.GetType() == typeof(OSPlatform));
        Console.WriteLine(boxed.ToString());
        Console.WriteLine(empty.ToString());
        Console.WriteLine(empty.GetHashCode());
        Console.WriteLine(array[0].Equals(empty));

        try { OSPlatform.Create(null); }
        catch (ArgumentNullException error) { Console.WriteLine(error.ParamName); }
        try { OSPlatform.Create(""); }
        catch (ArgumentException error) { Console.WriteLine(error.ParamName); }
    }

    public static void Host()
    {
        Console.WriteLine(RuntimeInformation.IsOSPlatform(OSPlatform.Windows));
        Console.WriteLine(RuntimeInformation.IsOSPlatform(OSPlatform.Linux));
        Console.WriteLine(RuntimeInformation.IsOSPlatform(OSPlatform.OSX));
        Console.WriteLine(RuntimeInformation.IsOSPlatform(OSPlatform.FreeBSD));
        Console.WriteLine(RuntimeInformation.IsOSPlatform(OSPlatform.Create("windengine-test")));
        try { Console.WriteLine(RuntimeInformation.IsOSPlatform(default)); }
        catch (ArgumentNullException error) { Console.WriteLine(error.ParamName); }
    }
}
