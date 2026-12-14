using System.Text;
using System.Diagnostics;

namespace WindEngine.Platforms.Linux;

internal static class LinuxRuntime
{
    internal static Encoding Latin1 { get; } = Encoding.GetEncoding(28591);

    internal static long TickCount64 =>
#if NETSTANDARD2_1
        (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency));
#else
        Environment.TickCount64;
#endif

    internal static unsafe void* AllocZeroed(nuint bytes) => AllocZeroed(bytes, 1);

    internal static unsafe void* AllocZeroed(nuint count, nuint stride)
    {
#if NETSTANDARD2_1
        int bytes = checked((int)(count * stride));
        var buffer = BclCompat.Alloc((nuint)bytes);
        new Span<byte>(buffer, bytes).Clear();
        return buffer;
#else
        return System.Runtime.InteropServices.NativeMemory.AllocZeroed(count, stride);
#endif
    }
}
