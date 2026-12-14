using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.FreeBSD;

/// <summary>Finds the RandR monitor currently containing most of the client window.</summary>
internal sealed unsafe class X11Monitors(nint display, nuint root, nuint window, int screen)
{
    private bool? supportsMonitors;
    private long nextQuery;
    private MonitorBounds? selected;

    internal (int Width, int Height) DisplaySize(int width, int height)
    {
        long now = Stopwatch.GetTimestamp();
        if (now >= nextQuery)
        {
            nextQuery = now + Stopwatch.Frequency / 4;
            selected = Query(width, height);
        }
        return selected is { } monitor ? (monitor.Width, monitor.Height) :
            (X11.XDisplayWidth(display, screen), X11.XDisplayHeight(display, screen));
    }

    internal void Invalidate() => nextQuery = 0;

    private MonitorBounds? Query(int width, int height)
    {
        if (!CanQuery() || X11.XTranslateCoordinates(display, window, root, 0, 0, out int x, out int y, out _) == 0)
            return null;

        MonitorInfo* native = Native.XRRGetMonitors(display, root, 1, out int count);
        if (native == null) return null;
        try
        {
            MonitorBounds? best = null;
            long bestOverlap = -1;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < count; i++)
            {
                MonitorInfo item = native[i];
                if (item.Width < 1 || item.Height < 1) continue;
                var candidate = new MonitorBounds(item.X, item.Y, item.Width, item.Height, item.Primary != 0);
                long overlap = candidate.Overlap(x, y, width, height);
                double distance = candidate.DistanceSquared(x + width * 0.5, y + height * 0.5);
                if (overlap > bestOverlap ||
                    overlap == bestOverlap && (distance < bestDistance ||
                        distance == bestDistance && candidate.Primary && best?.Primary != true))
                {
                    best = candidate;
                    bestOverlap = overlap;
                    bestDistance = distance;
                }
            }
            return best;
        }
        finally { Native.XRRFreeMonitors(native); }
    }

    private bool CanQuery()
    {
        if (supportsMonitors is { } value) return value;
        if (!FreeBSDInterop.TryLoad(Native.Library, out nint handle))
            return (supportsMonitors = false).Value;
        bool canRead = FreeBSDInterop.TryGetExport(handle, "XRRGetMonitors", out _) &&
            FreeBSDInterop.TryGetExport(handle, "XRRFreeMonitors", out _);
        FreeBSDInterop.Free(handle);
        if (!canRead) return (supportsMonitors = false).Value;
        try
        {
            supportsMonitors = Native.XRRQueryVersion(display, out int major, out int minor) != 0 &&
                (major > 1 || major == 1 && minor >= 5);
        }
        catch (EntryPointNotFoundException) { supportsMonitors = false; }
        return supportsMonitors.Value;
    }

    private readonly record struct MonitorBounds(int X, int Y, int Width, int Height, bool Primary)
    {
        internal long Overlap(int x, int y, int width, int height)
        {
            long w = Math.Max(0L, Math.Min((long)X + Width, (long)x + width) - Math.Max(X, x));
            long h = Math.Max(0L, Math.Min((long)Y + Height, (long)y + height) - Math.Max(Y, y));
            return w * h;
        }

        internal double DistanceSquared(double x, double y)
        {
            double dx = x - Math.Clamp(x, X, (double)X + Width);
            double dy = y - Math.Clamp(y, Y, (double)Y + Height);
            return dx * dx + dy * dy;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public nuint Name;
        public int Primary, Automatic, OutputCount, X, Y, Width, Height, MillimeterWidth, MillimeterHeight;
        public nint Outputs;
    }

    private static class Native
    {
        internal const string Library = "libXrandr.so.2";
        [DllImport(Library)] internal static extern int XRRQueryVersion(nint display, out int major, out int minor);
        [DllImport(Library)] internal static extern MonitorInfo* XRRGetMonitors(nint display, nuint window, int active, out int count);
        [DllImport(Library)] internal static extern void XRRFreeMonitors(MonitorInfo* monitors);
    }
}
