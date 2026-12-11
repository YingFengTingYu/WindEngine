using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.Platforms.Linux;

internal static class LinuxAbiSmoke
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Aligned<T> where T : struct { public byte Prefix; public T Value; }

    private static long ManagedSize<T>() where T : struct => Unsafe.SizeOf<T>();
    private static long ManagedAlignment<T>() where T : struct
    {
        Aligned<T> pair = default;
        return Unsafe.ByteOffset(ref pair.Prefix, ref Unsafe.As<T, byte>(ref pair.Value));
    }

    public static void Run(string manifest)
    {
        var types = typeof(LinuxHost).Assembly;
        var failures = new List<string>();
        int checkedCount = 0;
        foreach (string line in File.ReadLines(manifest))
        {
            var fields = line.Split('=', 2);
            string key = fields[0];
            long expected = long.Parse(fields[1], CultureInfo.InvariantCulture);
            long actual;
            switch (key)
            {
                case "@XEvent": actual = 24 * IntPtr.Size; break;
                case "@OpenFlags": actual = EvdevGamepads.OpenFlags; break;
                case "@UploadEffect": actual = (long)EvdevGamepads.UploadEffectRequest; break;
                default:
                    int dot = key.LastIndexOf('.');
                    var type = types.GetType("WindEngine.Platforms.Linux." + key[..dot], throwOnError: true)!;
                    string member = key[(dot + 1)..];
                    if (member == "size")
                    {
                        actual = Evaluate(nameof(ManagedSize), type);
                        long marshalled = Marshal.SizeOf(type);
                        if (marshalled != expected)
                            failures.Add($"{key} (marshalled): C={expected}, C#={marshalled}");
                    }
                    else if (member == "align")
                        actual = Evaluate(nameof(ManagedAlignment), type);
                    else
                    {
                        var field = type.GetField(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        member = field?.Name ?? $"<{member}>k__BackingField";
                        actual = Marshal.OffsetOf(type, member).ToInt64();
                    }
                    break;
            }
            if (actual != expected) failures.Add($"{key}: C={expected}, C#={actual}");
            checkedCount++;
        }
        if (checkedCount < 100) throw new InvalidOperationException("Incomplete ABI manifest.");
        if (failures.Count != 0) throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
        Console.WriteLine($"{RuntimeInformation.ProcessArchitecture} ({8 * IntPtr.Size}-bit): {checkedCount} native ABI values match.");
    }

    private static long Evaluate(string method, Type type) =>
        (long)typeof(LinuxAbiSmoke).GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(type).Invoke(null, null)!;
}
