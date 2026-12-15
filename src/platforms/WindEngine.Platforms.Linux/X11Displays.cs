using System.Runtime.InteropServices;
namespace WindEngine.Platforms.Linux;

public readonly record struct LinuxDisplayMode(int Width, int Height, double? RefreshRate);
/// <summary>An active desktop output. Device names are optional and session-specific.</summary>
/// <param name="DeviceName">Output selector; null when the window system has not advertised one.</param>
/// <param name="Description">Optional user-facing label.</param>
/// <param name="X">X11 root-relative placement, or null on Wayland.</param>
/// <param name="Y">X11 root-relative placement, or null on Wayland.</param>
/// <param name="CurrentMode">Current pixel mode, separate from logical window coordinates.</param>
/// <param name="IsPrimary">Primary status; null on Wayland.</param>
/// <param name="Modes">Modes the desktop advertises; not a promise that they can be set.</param>
public sealed record LinuxDisplay(string DeviceName, string Description, int? X, int? Y,
    LinuxDisplayMode CurrentMode, bool? IsPrimary, IReadOnlyList<LinuxDisplayMode> Modes);

internal static unsafe class X11Displays
{
    private const string RandR = "libXrandr.so.2";

    internal static IReadOnlyList<LinuxDisplay> Enumerate(nint display, nuint root, int screen)
    {
        LinuxDisplay Fallback() => new(null, $"X11 screen {screen}", 0, 0, new(X11.XDisplayWidth(display, screen),
            X11.XDisplayHeight(display, screen), null), true, Array.Empty<LinuxDisplayMode>());
        try
        {
            if (XRRQueryVersion(display, out int major, out int minor) == 0 || major < 1 || major == 1 && minor < 2)
                return [Fallback()];
            bool modern = major > 1 || minor > 2;
            ScreenResources* resources = modern ? XRRGetScreenResourcesCurrent(display, root) : XRRGetScreenResources(display, root);
            if (resources == null) return [Fallback()];
            try
            {
                if (resources->ModeCount is < 0 or > 16384 || resources->OutputCount is < 0 or > 1024 ||
                    resources->ModeCount != 0 && resources->Modes == null || resources->OutputCount != 0 && resources->Outputs == null)
                    return [Fallback()];
                nuint primary = modern ? XRRGetOutputPrimary(display, root) : 0;
                Dictionary<nuint, LinuxDisplayMode> modes = new();
                for (int i = 0; i < resources->ModeCount; ++i)
                {
                    ModeInfo m = resources->Modes[i];
                    modes[m.Id] = new((int)m.Width, (int)m.Height, Refresh(m.DotClock, m.HorizontalTotal, m.VerticalTotal, m.Flags));
                }
                List<LinuxDisplay> results = new();
                for (int i = 0; i < resources->OutputCount; ++i)
                {
                    nuint id = resources->Outputs[i];
                    OutputInfo* output = XRRGetOutputInfo(display, resources, id);
                    if (output == null) continue;
                    try
                    {
                        if (output->Connection != 0 || output->Crtc == 0 || output->Name == 0 || output->NameLength is < 1 or > 1024)
                            continue;
                        CrtcInfo* crtc = XRRGetCrtcInfo(display, resources, output->Crtc);
                        if (crtc == null) continue;
                        try
                        {
                            if (crtc->Width == 0 || crtc->Height == 0) continue;
                            List<LinuxDisplayMode> available = new();
                            if (output->Modes != null && output->ModeCount is > 0 and <= 16384)
                                for (int m = 0; m < output->ModeCount; ++m)
                                    if (modes.TryGetValue(output->Modes[m], out var mode) && !available.Contains(mode))
                                        available.Add(mode);
                            if (!modes.TryGetValue(crtc->Mode, out var current))
                                current = new((int)crtc->Width, (int)crtc->Height, null);
                            results.Add(new(Marshal.PtrToStringAnsi(output->Name, output->NameLength), null,
                                crtc->X, crtc->Y, current, modern ? id == primary : null, available.AsReadOnly()));
                        }
                        finally { XRRFreeCrtcInfo(crtc); }
                    }
                    finally { XRRFreeOutputInfo(output); }
                }
                if (results.Count == 0) results.Add(Fallback());
                return results.AsReadOnly();
            }
            finally { XRRFreeScreenResources(resources); }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { return [Fallback()]; }
    }

    internal static double? Refresh(nuint clock, uint horizontal, uint vertical, nuint flags)
    {
        if (clock == 0 || horizontal == 0 || vertical == 0) return null;
        double value = (double)clock / horizontal / vertical;
        if ((flags & 0x10) != 0) value *= 2;
        if ((flags & 0x20) != 0) value /= 2;
        return value;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ModeInfo
    {
        internal nuint Id;
        internal uint Width, Height;
        internal nuint DotClock;
        internal uint HorizontalStart, HorizontalEnd, HorizontalTotal, HorizontalSkew;
        internal uint VerticalStart, VerticalEnd, VerticalTotal;
        private nint Name;
        private uint NameLength;
        internal nuint Flags;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct ScreenResources
    {
        private nuint Timestamp, ConfigTimestamp;
        private int CrtcCount;
        private nint Crtcs;
        internal int OutputCount;
        internal nuint* Outputs;
        internal int ModeCount;
        internal ModeInfo* Modes;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct OutputInfo
    {
        private nuint Timestamp;
        internal nuint Crtc;
        internal nint Name;
        internal int NameLength;
        private nuint MillimeterWidth, MillimeterHeight;
        internal ushort Connection;
        private ushort SubpixelOrder;
        private int CrtcCount;
        private nint Crtcs;
        private int CloneCount;
        private nint Clones;
        internal int ModeCount;
        private int PreferredCount;
        internal nuint* Modes;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct CrtcInfo
    {
        private nuint Timestamp;
        internal int X, Y;
        internal uint Width, Height;
        internal nuint Mode;
        private ushort Rotation;
        private int OutputCount;
        private nint Outputs;
        private ushort Rotations;
        private int PossibleCount;
        private nint Possible;
    }

    [DllImport(RandR)] private static extern int XRRQueryVersion(nint display, out int major, out int minor);
    [DllImport(RandR)] private static extern ScreenResources* XRRGetScreenResources(nint display, nuint root);
    [DllImport(RandR)] private static extern ScreenResources* XRRGetScreenResourcesCurrent(nint display, nuint root);
    [DllImport(RandR)] private static extern void XRRFreeScreenResources(ScreenResources* value);
    [DllImport(RandR)] private static extern nuint XRRGetOutputPrimary(nint display, nuint root);
    [DllImport(RandR)] private static extern OutputInfo* XRRGetOutputInfo(nint display, ScreenResources* value, nuint output);
    [DllImport(RandR)] private static extern void XRRFreeOutputInfo(OutputInfo* value);
    [DllImport(RandR)] private static extern CrtcInfo* XRRGetCrtcInfo(nint display, ScreenResources* value, nuint crtc);
    [DllImport(RandR)] private static extern void XRRFreeCrtcInfo(CrtcInfo* value);
}
