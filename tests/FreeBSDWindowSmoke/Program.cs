using System.Reflection;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Input;
using WindEngine.Platforms.FreeBSD;
using WindEngine.Platforms.FreeBSD.Audio;

if (args is ["--notifications", var variant, ..])
{
    string fixture = args switch
    {
        [_, _] => null,
        [_, _, "--fixture-address", var address] when !string.IsNullOrWhiteSpace(address) => address,
        _ => throw new ArgumentException("Expected --notifications <actions|no-actions|unavailable> [--fixture-address <address>].")
    };
    NotificationSmoke.Run(variant, fixture);
    return;
}

if (args is ["--managed"] or ["--abi", _])
{
    Check(EvdevGamepads.OpenFlags == 0x00100104, "FreeBSD O_* flags");
    Check(EvdevGamepads.ReadRequest(2, 8) == 0x40084502, "EVIOCGID");
    Check(OssAudio.PcmRequest(2) == 0xc0045002, "SNDCTL_DSP_SPEED");
    Check(OssAudio.PcmRequest(5) == 0xc0045005, "SNDCTL_DSP_SETFMT");
    Check(Marshal.SizeOf<EvdevAxis>() == 24, "struct input_absinfo");

    byte[] keys = new byte[EvdevMapping.KeyBytes], axes = new byte[8];
    static void Set(byte[] bits, int bit) => bits[bit / 8] |= (byte)(1 << (bit % 8));
    Set(keys, 0x130); Set(axes, 0); Set(axes, 16);
    var mapping = EvdevMapping.Create("Test Controller", 3, 0, 0, 0, keys, axes);
    Check(mapping != null, "Gamepad classification");
    EvdevAxis[] values = new EvdevAxis[EvdevMapping.AxisCount];
    values[0] = new() { Minimum = -32768, Maximum = 32767, Value = 32767 };
    values[16] = new() { Minimum = -1, Maximum = 1, Value = -1 };
    var state = mapping.Read(55, keys, values);
    Check(state.IsConnected && state.DeviceId == 55 &&
        state.LeftStick.X == 1 && state.Buttons.HasFlag(InputGamePadButtons.A | InputGamePadButtons.DPadLeft), "Mapped button and digital hat");

    var attempts = new List<GraphicsBackend>();
    var fallback = FreeBSDGraphicsSelection.Create(GraphicsBackend.Auto, null, name =>
    {
        attempts.Add(name);
        return name == GraphicsBackend.OpenGLES ? "GLES" : throw new NotSupportedException();
    }, out var selected);
    Check(fallback == "GLES" && selected == GraphicsBackend.OpenGLES &&
        attempts.SequenceEqual([GraphicsBackend.Vulkan, GraphicsBackend.OpenGL, GraphicsBackend.OpenGLES]), "Auto order");
    Check(FreeBSDGraphicsSelection.Create(GraphicsBackend.Auto, "OpenGL", name => name, out _) == GraphicsBackend.OpenGL,
        "Saved GL preferred");

    if (args is ["--abi", var manifest])
    {
        Type inputEvent = typeof(EvdevGamepads).GetNestedType("InputEvent", BindingFlags.NonPublic);
        Type inputId = typeof(EvdevGamepads).GetNestedType("InputId", BindingFlags.NonPublic);
        Type pollfd = typeof(WaylandWindow).GetNestedType("PollFd", BindingFlags.NonPublic);
        var managed = new Dictionary<string, ulong>
        {
            ["evdev-open"] = (ulong)EvdevGamepads.OpenFlags,
            ["evdev-id-request"] = (ulong)EvdevGamepads.ReadRequest(2, Marshal.SizeOf(inputId)),
            ["evdev-abs-request"] = (ulong)EvdevGamepads.ReadRequest(0x40, Marshal.SizeOf<EvdevAxis>()),
            ["evdev-keys-request"] = (ulong)EvdevGamepads.ReadRequest(0x18, EvdevMapping.KeyBytes),
            ["input-id"] = (ulong)Marshal.SizeOf(inputId),
            ["input-event"] = (ulong)Marshal.SizeOf(inputEvent),
            ["input-event-type"] = (ulong)Marshal.OffsetOf(inputEvent, "Type"),
            ["input-event-value"] = (ulong)Marshal.OffsetOf(inputEvent, "Value"),
            ["input-axis"] = (ulong)Marshal.SizeOf<EvdevAxis>(),
            ["oss-format"] = (ulong)OssAudio.PcmRequest(5), ["oss-channels"] = (ulong)OssAudio.PcmRequest(6),
            ["oss-rate"] = (ulong)OssAudio.PcmRequest(2), ["oss-fragment"] = (ulong)OssAudio.PcmRequest(10),
            ["oss-s16le"] = 0x10, ["oss-s16be"] = 0x20,
            ["shm-anon"] = 1, ["errno-again"] = OssAudio.Again, ["errno-interrupted"] = OssAudio.Interrupted,
            ["lc-ctype"] = 2, ["pollfd"] = (ulong)Marshal.SizeOf(pollfd), ["nfds-t"] = sizeof(uint), ["off-t"] = sizeof(long)
        };
        foreach (string line in File.ReadLines(manifest))
        {
            string[] pair = line.Split('=');
            ulong native = ulong.Parse(pair[1], System.Globalization.CultureInfo.InvariantCulture);
            Check(managed.Remove(pair[0], out ulong actual) && actual == native,
                $"{pair[0]}: native {native}, managed {actual}");
        }
        Check(managed.Count == 0, "Incomplete native ABI fixture");
        Console.WriteLine("PASS: 22 native/managed FreeBSD ABI checks");
    }

    Check(AtSpiNative.IsLocalBusAddress("unix:path=/tmp/bus;unix:path=/tmp/other"), "Local D-Bus addresses");
    Check(!AtSpiNative.IsLocalBusAddress("autolaunch:") &&
        !AtSpiNative.IsLocalBusAddress("unix:path=/tmp/bus;tcp:host=localhost,port=5555"),
        "Do not auto-launch or connect to network D-Bus addresses");
    string previousBus = Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS");
    try
    {
        Environment.SetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS", null);
        bool unavailable = false;
        try { _ = FreeBSDPortalFiles.PickAsync("", default).GetAwaiter().GetResult(); }
        catch (PlatformNotSupportedException) { unavailable = true; }
        Check(unavailable, "A missing optional desktop portal does not auto-launch D-Bus");
    }
    finally { Environment.SetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS", previousBus); }

    if (FreeBSDInterop.IsFreeBSD)
    {
        uint[] pixels = [0xff000000, 0xff010203, 0xff123456, 0xffffffff];
        using var shared = WaylandWindow.CreatePixelStorage(pixels);
        Check(!shared.IsInvalid && NativeChecks.ReadAndCheckPixels(shared, pixels),
            "FreeBSD anonymous Wayland buffer round trip");
        NativeChecks.VerifyLoaderAndCallback();
        Console.WriteLine("PASS: FreeBSD Wayland shared pixel buffer");
    }

    Console.WriteLine("PASS: FreeBSD managed regression");
    return;
}

if (args is not [var window, var backend] ||
    !Enum.TryParse(window, true, out FreeBSDWindowSystem protocol) ||
    !Enum.TryParse(backend, true, out GraphicsBackend graphics))
    throw new ArgumentException("Expected --managed, --abi <manifest> or <X11|Wayland> <OpenGL|OpenGLES|Vulkan|Auto>.");

var host = new FreeBSDHost(new()
{
    Title = "WindEngine FreeBSD smoke", ApplicationId = "windengine-freebsd-smoke",
    Width = 360, Height = 240, WindowSystem = protocol, Backend = graphics,
    EnableAudio = false, EnableMicrophone = false
});
FrameSmoke app = null;
host.Run(services => app = new FrameSmoke(services));
Check(app?.Draws >= 4 && host.ActiveGraphicsBackend != GraphicsBackend.Auto, "Window rendered four frames");
Console.WriteLine($"PASS: {protocol}/{host.ActiveGraphicsBackend}, {app.Draws} frames, normally exited");

static void Check(bool value, string message)
{
    if (!value) throw new InvalidOperationException(message);
}

sealed class FrameSmoke(AppHostServices services) : Application(services)
{
    public int Draws { get; private set; }
    protected override void OnInitialize() => RunWhenInactive = true; // Xvfb has no window manager to grant focus.
    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(23, 85, 174));
        if (++Draws >= 4) RequestExit();
    }
}

static unsafe class NativeChecks
{
    [DllImport("libc.so.7", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint pread(Microsoft.Win32.SafeHandles.SafeFileHandle fd, void* bytes, nuint length, long offset);
    [DllImport("libc.so.7", CallingConvention = CallingConvention.Cdecl)]
    private static extern void qsort(void* data, nuint count, nuint elementSize, nint compare);

    internal static bool ReadAndCheckPixels(Microsoft.Win32.SafeHandles.SafeFileHandle handle, uint[] pixels)
    {
        uint[] actual = new uint[pixels.Length + 1];
        fixed (uint* start = actual)
        {
            nint count = pread(handle, start, (nuint)(actual.Length * sizeof(uint)), 0);
            return count == pixels.Length * sizeof(uint) && pixels.SequenceEqual(actual.Take(pixels.Length));
        }
    }

    private static readonly nint comparator = FreeBSDCallbacks.Root(new FreeBSDCallbacks.Callback2_2(Compare));
    private static int Compare(nint left, nint right) => (*(int*)left).CompareTo(*(int*)right);

    internal static void VerifyLoaderAndCallback()
    {
        nint library = FreeBSDInterop.Load("libc.so.7");
        try
        {
            if (FreeBSDInterop.GetExport(library, "getpid") == 0 ||
                FreeBSDInterop.TryGetExport(library, "windengine_no_such_symbol", out _))
                throw new InvalidOperationException("FreeBSD system dynamic loader");
        }
        finally { FreeBSDInterop.Free(library); }
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        int* order = stackalloc int[4] { 71, 2, -5, 10 };
        qsort(order, 4, sizeof(int), comparator);
        if (order[0] != -5 || order[1] != 2 || order[2] != 10 || order[3] != 71)
            throw new InvalidOperationException("FreeBSD reverse callback lifetime or ABI");
        Console.WriteLine("PASS: Native FreeBSD rtld symbol lookup and rooted C callback");
    }
}
