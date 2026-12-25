using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Vulkan;
using WindEngine.Input;
using WindEngine.Platforms.NetBSD;
using WindEngine.Platforms.NetBSD.Audio;
using WindEngine.Platforms.NetBSD.Notifications;

if (args is ["--managed"] or ["--abi", _])
{
    var attempts = new List<GraphicsBackend>();
    var fallback = NetBSDGraphicsSelection.Create(GraphicsBackend.Auto, null, name =>
    {
        attempts.Add(name);
        return name == GraphicsBackend.OpenGLES ? "GLES" : throw new NotSupportedException();
    }, out var selected);
    Check(fallback == "GLES" && selected == GraphicsBackend.OpenGLES &&
        attempts.SequenceEqual([GraphicsBackend.Vulkan, GraphicsBackend.OpenGL, GraphicsBackend.OpenGLES]), "Auto order");
    Check(NetBSDGraphicsSelection.Create(GraphicsBackend.Auto, "OpenGL", name => name, out _) == GraphicsBackend.OpenGL,
        "Saved GL preferred");

    var hostStub = new NetBSDHost();
    var surface = new NoVulkanSurface();
    try
    {
        _ = new VulkanGraphicsDriver(hostStub, default, surface);
        Check(false, "Vulkan must reject a missing handle");
    }
    catch (ArgumentException error) { Check(error.ParamName == "loaderHandle", "Existing constructor overload"); }
    try
    {
        _ = new VulkanGraphicsDriver(hostStub, surface, (instance, name) => 0);
        Check(false, "Vulkan must reject a missing instance procedure");
    }
    catch (EntryPointNotFoundException error)
    { Check(error.Message.Contains("vkEnumerateInstanceExtensionProperties"), "Native procedure resolver overload"); }

    NotificationActivations delivered = new();
    delivered.Record(":1.1", 17, "庄园\0激活");
    Check(!delivered.Take(":1.2", 17, out _) &&
        delivered.Take(":1.1", 17, out string payload) && payload == "庄园\0激活" &&
        !delivered.Take(":1.1", 17, out _), "Activation only from delivery daemon, once, with exact payload");
    delivered.Record(":1.1", 18, "dismissed");
    delivered.Forget(":1.1", 18);
    Check(!delivered.Take(":1.1", 18, out _), "Dismissed notification cannot activate");

    byte[] gamepad =
    [
        0x05,0x01,0x09,0x05,0xa1,0x01,
        0x85,0x03,
        0x09,0x30,0x09,0x31,0x15,0x81,0x25,0x7f,0x75,0x08,0x95,0x02,0x81,0x02,
        0x09,0x39,0x15,0x00,0x25,0x07,0x75,0x04,0x95,0x01,0x81,0x42,
        0x05,0x09,0x19,0x01,0x29,0x04,0x15,0x00,0x25,0x01,0x75,0x01,0x95,0x04,0x81,0x02,
        0xc0
    ];
    Check(UsbGamepadLayout.Parse(gamepad, 0) == null, "Ignore reports for other uhid nodes");
    Check(UsbGamepadLayout.Parse(gamepad.Take(gamepad.Length - 1).ToArray(), 3) == null, "Reject truncated descriptor");
    var layout = UsbGamepadLayout.Parse(gamepad, 3);
    Check(layout?.ReportBytes == 3, "Report payload excludes the kernel-bound report ID");
    var state = layout.Read([127, 129, 0x14], 12);
    Check(state.DeviceId == 12 && state.LeftStick == new InputPoint(1, 1) &&
        state.Buttons == (InputGamePadButtons.A | InputGamePadButtons.DPadDown), "HID signed axes, hat and button");
    Check(layout.Read([0, 0, 8], 12).Buttons == 0, "Null hat");
    Check(NetBSDDisplays.Refresh(148500000, 2200, 1125, 0) == 60 &&
        NetBSDDisplays.Refresh(148500000, 2200, 1125, 0x10) == 120 &&
        NetBSDDisplays.Refresh(0, 0, 0, 0) == null, "RandR refresh calculation");

    if (args is ["--abi", var manifest])
    {
        var expected = new Dictionary<string, ulong>
        {
            ["audio-prinfo"] = (ulong)Marshal.SizeOf<NetBsdAudio.ChannelInfo>(),
            ["audio-info"] = (ulong)Marshal.SizeOf<NetBsdAudio.AudioInfo>(),
            ["audio-pause"] = (ulong)Marshal.OffsetOf<NetBsdAudio.ChannelInfo>("Pause"),
            ["audio-record"] = (ulong)Marshal.OffsetOf<NetBsdAudio.AudioInfo>("Record"),
            ["audio-mode"] = (ulong)Marshal.OffsetOf<NetBsdAudio.AudioInfo>("Mode"),
            ["audio-setinfo"] = (ulong)NetBsdAudio.SetInfoRequest,
            ["uhid-getdesc"] = UsbGamepads.GetDescriptor, ["uhid-getid"] = UsbGamepads.GetReportId,
            ["uhid-open"] = UsbGamepads.OpenFlags, ["again"] = NetBsdAudio.Again, ["interrupted"] = NetBsdAudio.Interrupted,
            ["xclient"] = (ulong)Marshal.SizeOf<X11.ClientEvent>(), ["xbutton"] = (ulong)Marshal.SizeOf<X11.PointerEvent>(),
            ["rrmode"] = (ulong)Marshal.SizeOf<NetBSDDisplays.ModeInfo>(), ["rrscreen"] = (ulong)Marshal.SizeOf<NetBSDDisplays.ScreenResources>(),
            ["rroutput"] = (ulong)Marshal.SizeOf<NetBSDDisplays.OutputInfo>(), ["rrcrtc"] = (ulong)Marshal.SizeOf<NetBSDDisplays.CrtcInfo>(),
            ["rrmode-flags"] = (ulong)Marshal.OffsetOf<NetBSDDisplays.ModeInfo>("Flags"),
            ["rroutput-modes"] = (ulong)Marshal.OffsetOf<NetBSDDisplays.OutputInfo>("Modes"),
            ["rrcrtc-mode"] = (ulong)Marshal.OffsetOf<NetBSDDisplays.CrtcInfo>("Mode"),
        };
        foreach (string line in File.ReadLines(manifest))
        {
            string[] pair = line.Split('=');
            ulong value = ulong.Parse(pair[1], System.Globalization.CultureInfo.InvariantCulture);
            Check(expected.Remove(pair[0], out ulong managed) && value == managed, $"ABI: {line}, managed {managed}");
        }
        Check(expected.Count == 0, "Incomplete ABI manifest");
        Console.WriteLine("PASS NetBSD native/managed ABI");
    }
    Console.WriteLine("PASS NetBSD managed HID, display refresh, notifications and Vulkan resolver");
    return;
}

if (args is ["--audio-playback"] or ["--audio-capture"])
{
    if (!NetBSDInterop.IsNetBSD) throw new PlatformNotSupportedException("Run the audio probe on NetBSD.");
    bool capture = args[0] == "--audio-capture";
    int rate = capture ? 48000 : 44100, channels = capture ? 1 : 2;
    int fd = NetBsdAudio.TryOpen(capture, ref rate, channels);
    Check(fd >= 0, "Open/configure /dev/audio");
    try
    {
        short[] pcm = new short[rate * channels / 4];
        if (!capture)
            for (int i = 0; i < pcm.Length; ++i)
                pcm[i] = (short)(4000 * Math.Sin((i / channels) * (2 * Math.PI * 440 / rate)));
        int offset = 0;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        unsafe
        {
            fixed (short* data = pcm)
            {
                while (offset < pcm.Length * 2 && timer.ElapsedMilliseconds < 2500)
                {
                    byte* pointer = (byte*)data + offset;
                    nuint remaining = (nuint)(pcm.Length * 2 - offset);
                    nint count = capture ? NetBsdAudio.read(fd, pointer, remaining) : NetBsdAudio.write(fd, pointer, remaining);
                    if (count > 0) offset += (int)count;
                    else if (count == 0 || NetBSDInterop.LastError() is NetBsdAudio.Again or NetBsdAudio.Interrupted) Thread.Sleep(4);
                    else throw new IOException("audio(4) transfer failed.");
                }
            }
        }
        Check(offset == pcm.Length * 2, $"Expected audio transfer, got {offset} bytes");
        if (!capture) Thread.Sleep(350);
        Console.WriteLine($"PASS NetBSD {(capture ? "capture" : "playback")}: {rate} Hz/{channels} ch, {offset} bytes");
    }
    finally { NetBsdAudio.close(fd); }
    return;
}

if (args is ["--displays"])
{
    var displays = NetBSDHost.GetDisplays();
    Check(displays.Count > 0 && displays.All(monitor => monitor.Width > 0 && monitor.Height > 0), "X11 display geometry");
    foreach (var display in displays)
        Console.WriteLine($"{display.DeviceName}: {display.Width}x{display.Height}+{display.X}+{display.Y} @ {display.RefreshRate?.ToString("0.###") ?? "unknown"} Hz; {display.Modes.Count} modes");
    return;
}

if (args.Length != 1 || !Enum.TryParse(args[0], true, out GraphicsBackend backend))
    throw new ArgumentException("Expected --managed, --abi <file>, --displays, --audio-playback, --audio-capture or OpenGL|OpenGLES|Vulkan|Auto.");
var host = new NetBSDHost(new()
{
    Title = "WindEngine NetBSD smoke", ApplicationId = "windengine-netbsd-smoke", Width = 360, Height = 240,
    EnableAudio = false, EnableMicrophone = false, Backend = backend
});
FrameSmoke app = null;
host.Run(services => app = new FrameSmoke(services));
Check(app?.Draws >= 4 && host.ActiveGraphicsBackend != GraphicsBackend.Auto, "Rendered frames");
Console.WriteLine($"PASS NetBSD X11/{host.ActiveGraphicsBackend} rendered, read back and presented");

static void Check(bool value, string message)
{
    if (!value) throw new InvalidOperationException(message);
}

sealed class FrameSmoke(AppHostServices services) : Application(services)
{
    public int Draws { get; private set; }
    protected override void OnInitialize() => RunWhenInactive = true;
    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        var expected = new Color(23, 85, 174);
        if (Draws == 0)
        {
            using var target = Render.CreateSceneRenderTarget(8, 8);
            using (var scope = Render.BorrowGraphics(target)) scope.Graphics.Clear(expected);
            int[] pixels = new int[64];
            Render.GraphicsDriver.GetImageData(target, pixels);
            if (unchecked((uint)pixels[18]) != 0xffae5517) throw new InvalidOperationException($"Pixel mismatch: 0x{pixels[18]:X8}");
        }
        graphics.Clear(expected);
        if (++Draws >= 4) RequestExit();
    }
}

sealed class NoVulkanSurface : IVulkanPlatformSurface
{
    public IReadOnlyList<string> RequiredInstanceExtensions => Array.Empty<string>();
    public bool RequiresPersistentMappedMemoryFlush => false;
    public bool RequiresSurfaceTransformCompensation => false;
    public ulong CreateSurface(nint instance, Func<string, nint> getInstanceProcAddress) => 0;
}
