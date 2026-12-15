using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Linux;

internal sealed unsafe partial class WaylandWindow
{
    private readonly Dictionary<uint, uint> outputGlobals = new();
    private readonly Dictionary<nint, OutputState> outputs = new();
    private readonly HashSet<nint> visibleOutputs = new();
    private readonly List<nint> removedOutputs = new();
    private bool outputRegistryChanged;
    private const int ScaleUnits = 120;
    private int outputScale = 1, bufferScale = 1, fractionalUnits;
    private int bufferUnits = ScaleUnits, destinationWidth, destinationHeight;
    private uint fractionalName, viewporterName;
    private nint fractionalManager, fractionalScale, viewporter, viewport;
    private int EffectiveScaleUnits => fractionalUnits > 0 ? fractionalUnits : outputScale * ScaleUnits;
    private int outputWidth, outputHeight;
    private float CoordinateScale => (EffectiveScaleUnits / (float)ScaleUnits) / 256f;
    internal int PixelWidth => ScalePixels(Width);
    internal int PixelHeight => ScalePixels(Height);
    internal int DisplayWidth => outputWidth > 0 ? outputWidth : PixelWidth;
    internal int DisplayHeight => outputHeight > 0 ? outputHeight : PixelHeight;
    internal bool NeedsBufferScale => EffectiveScaleUnits != bufferUnits
        || (fractionalUnits > 0 && (Width != destinationWidth || Height != destinationHeight));
    // Wayland recommends rounding positive half-way values up.
    private int ScalePixels(int logical) =>
        (int)Math.Clamp(((long)logical * EffectiveScaleUnits + ScaleUnits / 2) / ScaleUnits, 1, int.MaxValue);

    private sealed class OutputState(uint name)
    {
        public readonly uint Name = name;
        public int Width, Height, Transform, Scale = 1;
        public int PendingWidth, PendingHeight, PendingTransform, PendingScale = 1;
        public int Refresh, PendingRefresh;
        public string Label, Description, PendingLabel, PendingDescription;
        public readonly HashSet<LinuxDisplayMode> Modes = new();
        public IReadOnlyList<LinuxDisplayMode> SnapshotModes = Array.Empty<LinuxDisplayMode>();
        public void Commit()
        {
            (Width, Height, Transform, Scale, Refresh, Label, Description) =
                (PendingWidth, PendingHeight, PendingTransform, PendingScale, PendingRefresh, PendingLabel, PendingDescription);
            if (SnapshotModes.Count != Modes.Count) SnapshotModes = Array.AsReadOnly(Modes.ToArray());
        }
    }

    private static readonly nint* OutputListener = Listener(
        OutputGeometryAddress,
        OutputModeAddress,
        OutputDoneAddress,
        OutputScaleAddress,
        OutputNameThunk.Address,
        OutputDescriptionThunk.Address);
    // wl_surface is currently bound at <= v4. The only events at this version are enter/leave.
    private static readonly nint* WlSurfaceListener = Listener(
        SurfaceEnterOutputAddress,
        SurfaceLeaveOutputAddress);

    private void RefreshOutputs()
    {
        if (!outputRegistryChanged) return;
        outputRegistryChanged = false;
        foreach (var item in outputs)
            if (!outputGlobals.ContainsKey(item.Value.Name)) removedOutputs.Add(item.Key);
        foreach (nint proxy in removedOutputs)
        {
            outputs.Remove(proxy);
            visibleOutputs.Remove(proxy);
            ReleaseDevice(proxy, 0, 3);
        }
        bool changed = removedOutputs.Count != 0;
        removedOutputs.Clear();
        foreach (var global in outputGlobals)
        {
            if (outputs.Values.Any(output => output.Name == global.Key)) continue;
            nint proxy = Bind(global.Key, Protocol.Output, Math.Min(global.Value, 4));
            outputs.Add(proxy, new OutputState(global.Key));
            Listen(proxy, OutputListener);
        }
        if (changed) ChooseOutput();
    }

    internal IReadOnlyList<LinuxDisplay> GetDisplays() =>
        Array.AsReadOnly(outputs.Values.Where(item => item.Width > 0 && item.Height > 0)
            .OrderBy(item => item.Name)
            .Select(item => new LinuxDisplay(item.Label, item.Description, null, null,
                new(item.Width, item.Height, RefreshHz(item.Refresh)), null, item.SnapshotModes)).ToArray());

    private nint FindOutput(string name)
    {
        foreach (var (proxy, output) in outputs)
            if (outputGlobals.ContainsKey(output.Name) && string.Equals(output.Label, name, StringComparison.Ordinal))
                return proxy;
        return 0;
    }

    private static double? RefreshHz(int millihertz) => millihertz > 0 ? millihertz / 1000.0 : null;

    private void ChooseOutput()
    {
        OutputState best = null;
        foreach (nint proxy in visibleOutputs)
        {
            if (!outputs.TryGetValue(proxy, out var candidate)) continue;
            if (best == null || candidate.Scale > best.Scale ||
                (candidate.Scale == best.Scale && candidate.Name < best.Name)) best = candidate;
        }
        if (best == null)
        {
            // A monitor transition can briefly leave all outputs; keep the last scale until a new enter.
            outputWidth = outputHeight = 0;
            return;
        }
        int previousScale = EffectiveScaleUnits;
        outputScale = surface != 0 && wl_proxy_get_version(surface) >= 3 ? best.Scale : 1;
        RescaleInput(previousScale);
        bool turned = best.Transform is 1 or 3 or 5 or 7;
        (outputWidth, outputHeight) = turned ? (best.Height, best.Width) : (best.Width, best.Height);
    }

    private void RescaleInput(int oldUnits)
    {
        if (oldUnits == EffectiveScaleUnits) return;
        if (pointerFocused) UpdatePointerCoordinates(pointerX, pointerY);
        nativeInput?.RescaleTouches(EffectiveScaleUnits / (float)oldUnits);
    }

    private static readonly nint* FractionalListener =
        Listener(PreferredScaleAddress);

    private void CreateFractionalScale()
    {
        if (viewporterName == 0 || fractionalName == 0) return;
        viewporter = Bind(viewporterName, Protocol.Viewporter, 1);
        viewport = New(viewporter, 1, Protocol.Viewport, 1, surface);
        fractionalManager = Bind(fractionalName, Protocol.FractionalManager, 1);
        fractionalScale = New(fractionalManager, 1, Protocol.FractionalScale, 1, surface);
        Listen(fractionalScale, FractionalListener);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PreferredScaleCallback(nint handle, nint proxy, uint units);
    private static nint PreferredScaleAddress => PreferredScaleThunk.Address;
    private static class PreferredScaleThunk
    {
        private static readonly PreferredScaleCallback Handler = PreferredScale;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void PreferredScale(nint handle, nint proxy, uint units)
    {
        if (units == 0 || units > 8 * ScaleUnits) return;
        var window = Owner(handle);
        int previous = window.EffectiveScaleUnits;
        window.fractionalUnits = (int)units;
        window.RescaleInput(previous);
    }

    internal void ApplyBufferScale()
    {
        if (!NeedsBufferScale) return;
        nint scale = fractionalUnits > 0 ? 1 : outputScale;
        if (scale != bufferScale)
        {
            _ = MarshalRequest(surface, 8, &scale); // Applies with the next buffer commit.
            bufferScale = (int)scale;
        }
        if (fractionalUnits > 0 && (Width != destinationWidth || Height != destinationHeight))
        {
            nint* size = stackalloc nint[2] { Width, Height };
            _ = MarshalRequest(viewport, 2, size);
            (destinationWidth, destinationHeight) = (Width, Height);
        }
        bufferUnits = EffectiveScaleUnits;
    }

    private void DisposeFractionalScale()
    {
        if (fractionalScale != 0) Destroy(ref fractionalScale);
        if (fractionalManager != 0) Destroy(ref fractionalManager);
        if (viewport != 0) Destroy(ref viewport);
        if (viewporter != 0) Destroy(ref viewporter);
    }

    private void DisposeOutputs()
    {
        foreach (nint proxy in outputs.Keys) ReleaseDevice(proxy, 0, 3);
        outputs.Clear();
        visibleOutputs.Clear();
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SurfaceEnterOutputCallback(nint handle, nint proxy, nint output);
    private static nint SurfaceEnterOutputAddress => SurfaceEnterOutputThunk.Address;
    private static class SurfaceEnterOutputThunk
    {
        private static readonly SurfaceEnterOutputCallback Handler = SurfaceEnterOutput;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void SurfaceEnterOutput(nint handle, nint proxy, nint output)
    {
        var owner = Owner(handle);
        if (owner.outputs.ContainsKey(output) && owner.visibleOutputs.Add(output)) owner.ChooseOutput();
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SurfaceLeaveOutputCallback(nint handle, nint proxy, nint output);
    private static nint SurfaceLeaveOutputAddress => SurfaceLeaveOutputThunk.Address;
    private static class SurfaceLeaveOutputThunk
    {
        private static readonly SurfaceLeaveOutputCallback Handler = SurfaceLeaveOutput;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void SurfaceLeaveOutput(nint handle, nint proxy, nint output)
    {
        var owner = Owner(handle);
        if (owner.visibleOutputs.Remove(output)) owner.ChooseOutput();
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void OutputGeometryCallback(nint handle, nint proxy, int x, int y, int physicalWidth, int physicalHeight,
        int subpixel, nint make, nint model, int transform);
    private static nint OutputGeometryAddress => OutputGeometryThunk.Address;
    private static class OutputGeometryThunk
    {
        private static readonly OutputGeometryCallback Handler = OutputGeometry;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void OutputGeometry(nint handle, nint proxy, int x, int y, int physicalWidth, int physicalHeight,
        int subpixel, nint make, nint model, int transform)
    {
        var owner = Owner(handle);
        if (!owner.outputs.TryGetValue(proxy, out var output)) return;
        output.PendingTransform = transform;
        if (wl_proxy_get_version(proxy) < 2) { output.Commit(); owner.ChooseOutput(); }
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void OutputModeCallback(nint handle, nint proxy, uint flags, int width, int height, int refresh);
    private static nint OutputModeAddress => OutputModeThunk.Address;
    private static class OutputModeThunk
    {
        private static readonly OutputModeCallback Handler = OutputMode;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void OutputMode(nint handle, nint proxy, uint flags, int width, int height, int refresh)
    {
        var owner = Owner(handle);
        if (width <= 0 || height <= 0 || !owner.outputs.TryGetValue(proxy, out var output)) return;
        if (output.Modes.Count < 1024) output.Modes.Add(new(width, height, RefreshHz(refresh)));
        if ((flags & 1) != 0)
            (output.PendingWidth, output.PendingHeight, output.PendingRefresh) = (width, height, refresh);
        if (wl_proxy_get_version(proxy) < 2) { output.Commit(); owner.ChooseOutput(); }
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void OutputLabelCallback(nint handle, nint proxy, nint label);
    private static class OutputNameThunk
    {
        private static readonly OutputLabelCallback Handler = static (handle, proxy, label) =>
        {
            if (Owner(handle).outputs.TryGetValue(proxy, out var item)) item.PendingLabel = Marshal.PtrToStringUTF8(label);
        };
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static class OutputDescriptionThunk
    {
        private static readonly OutputLabelCallback Handler = static (handle, proxy, label) =>
        {
            if (Owner(handle).outputs.TryGetValue(proxy, out var item)) item.PendingDescription = Marshal.PtrToStringUTF8(label);
        };
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void OutputScaleCallback(nint handle, nint proxy, int scale);
    private static nint OutputScaleAddress => OutputScaleThunk.Address;
    private static class OutputScaleThunk
    {
        private static readonly OutputScaleCallback Handler = OutputScale;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void OutputScale(nint handle, nint proxy, int scale)
    {
        if (Owner(handle).outputs.TryGetValue(proxy, out var output))
            output.PendingScale = Math.Clamp(scale, 1, 8);
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void OutputDoneCallback(nint handle, nint proxy);
    private static nint OutputDoneAddress => OutputDoneThunk.Address;
    private static class OutputDoneThunk
    {
        private static readonly OutputDoneCallback Handler = OutputDone;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void OutputDone(nint handle, nint proxy)
    {
        var owner = Owner(handle);
        if (!owner.outputs.TryGetValue(proxy, out var output)) return;
        output.Commit();
        owner.ChooseOutput();
    }
}
