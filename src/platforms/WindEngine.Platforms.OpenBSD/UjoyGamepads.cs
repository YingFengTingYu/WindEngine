using System.Diagnostics;
using System.Runtime.InteropServices;
using WindEngine.Input;

namespace WindEngine.Platforms.OpenBSD;

/// <summary>Generic HID gamepad input through the OpenBSD base ujoy(4) and libusbhid.</summary>
internal sealed unsafe class UjoyGamepads : IDisposable
{
    internal const uint ReportIdRequest = 0x40045519; // _IOR('U', 25, int)
    private const string Lib = "libusbhid.so";
    private readonly Device[] devices = new Device[InputGamePadFrame.Capacity];
    private long nextScan;
    private int nextId;
    private bool available = true;
    internal InputGamePadFrame Frame { get; private set; }

    internal void Update(bool publish)
    {
        if (!available) return;
        InputGamePadFrame frame = default;
        try
        {
            for (int i = 0; i < devices.Length; i++)
                if (devices[i] is { } d && !d.Poll())
                {
                    d.Dispose();
                    devices[i] = null;
                    nextScan = 0;
                }
            long now = Stopwatch.GetTimestamp();
            if (now >= nextScan && Array.IndexOf(devices, null) >= 0)
            {
                nextScan = now + Stopwatch.Frequency;
                for (int node = 0; node < 32; node++)
                {
                    int empty = Array.IndexOf(devices, null);
                    if (empty < 0) break;
                    if (Array.Exists(devices, d => d?.Node == node)) continue;
                    if (Device.Open(node, nextId + 1) is not { } device) continue;
                    devices[empty] = device;
                    nextId++;
                }
            }
            if (publish)
                for (int i = 0; i < devices.Length; i++)
                    if (devices[i] is { } d) frame.SetSlot(i, d.State);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        { available = false; Dispose(); }
        Frame = frame;
    }

    internal GamepadCapabilities Capabilities(InputGamePadState state) =>
        !state.IsConnected || state.IsKeyboard ? default :
        Array.Find(devices, d => d?.State.DeviceId == state.DeviceId)?.Capabilities ?? default;

    public void Dispose()
    {
        for (int i = 0; i < devices.Length; i++) { devices[i]?.Dispose(); devices[i] = null; }
        Frame = default;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HidItem
    {
        internal uint UsagePage;
        internal int Minimum, Maximum, PhysicalMinimum, PhysicalMaximum, UnitExponent, Unit, ReportSize, ReportId, ReportCount;
        internal uint Usage;
        internal int UsageMinimum, UsageMaximum, DesignatorIndex, DesignatorMinimum, DesignatorMaximum,
            StringIndex, StringMinimum, StringMaximum, SetDelimiter, Collection, CollectionLevel, Kind;
        internal uint Flags, Position;
        internal nint Next;
    }

    private sealed class Device(int node, int fd, int id, int reportLength, HidItem[] fields) : IDisposable
    {
        private readonly byte[] data = new byte[reportLength + 4];
        internal int Node => node;
        internal InputGamePadState State { get; private set; } = new(id, 0, default);
        internal GamepadCapabilities Capabilities => new(true, "USB HID gamepad " + node, GamepadRumble.None);
        private bool Has(uint usage) => Array.Exists(fields, f => f.Usage == usage);

        internal static Device Open(int node, int id)
        {
            int fd = open("/dev/ujoy/" + node, 0x10000 | 0x100 | 4); // CLOEXEC | NOFOLLOW | NONBLOCK
            if (fd < 0) return null;
            nint desc = 0, parser = 0;
            Device opened = null;
            try
            {
                if (ioctl(fd, ReportIdRequest, out int reportId) < 0 || reportId is < 0 or > 255) return null;
                desc = hid_get_report_desc(fd);
                if (desc == 0) return null;
                int length = hid_report_size(desc, 0, reportId);
                if (length is < 1 or > 4096) return null;
                parser = hid_start_parse(desc, 1, reportId);
                if (parser == 0) return null;
                List<HidItem> fields = new();
                for (int i = 0; i < 1024 && hid_get_item(parser, out var item) > 0; i++)
                    if (Usable(item, length))
                    {
                        item.ReportId = 0; // ujoy/uhid already stripped it from the read buffer.
                        fields.Add(item);
                    }
                if (fields.Count == 0) return null;
                return opened = new(node, fd, id, length, fields.ToArray());
            }
            finally
            {
                if (parser != 0) hid_end_parse(parser);
                if (desc != 0) hid_dispose_report_desc(desc);
                if (opened == null) close(fd);
            }
        }

        internal bool Poll()
        {
            fixed (byte* pointer = data)
                for (int reads = 0; reads < 32; reads++)
                {
                    nint count = read(fd, pointer, (nuint)reportLength);
                    if (count == reportLength) Decode(pointer);
                    else if (count > 0) return false; // report bytes are atomic on ujoy
                    else if (count == 0) return false;
                    else
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error == 35) return true;
                        if (error != 4) return false;
                    }
                }
            return true;
        }

        private void Decode(byte* bytes)
        {
            InputGamePadButtons buttons = 0;
            float x = 0, y = 0, z = 0, rx = 0, ry = 0, rz = 0, lt = 0, rt = 0;
            bool rightRotation = Has(0x10033) && Has(0x10034);
            bool dedicatedLeft = Has(0x200c5), dedicatedRight = Has(0x200c4);
            foreach (var item in fields)
            {
                int value = hid_get_data(bytes, in item);
                double unit = item.Maximum > item.Minimum ?
                    Math.Clamp(((double)value - item.Minimum) / ((double)item.Maximum - item.Minimum), 0, 1) : .5;
                float stick = (float)(unit * 2 - 1);
                switch (item.Usage)
                {
                    case 0x10030: x = stick; break;
                    case 0x10031: y = -stick; break;
                    case 0x10032: z = stick; if (rightRotation && !dedicatedLeft) lt = (float)unit; break;
                    case 0x10033: rx = stick; break;
                    case 0x10034: ry = -stick; break;
                    case 0x10035: rz = -stick; if (rightRotation && !dedicatedRight) rt = (float)unit; break;
                    case 0x10039: buttons |= Hat(value - item.Minimum); break;
                    case 0x200c4: rt = (float)unit; break;
                    case 0x200c5: lt = (float)unit; break;
                    default: if (value != 0) buttons |= Button(item.Usage); break;
                }
            }
            State = new(id, buttons, new(x, y), lt, rt, rightRotation ? new(rx, ry) : new(z, rz));
        }
        public void Dispose() => close(fd);
    }

    internal static bool Usable(HidItem item, int length) =>
        item.Kind == 0 && (item.Flags & 3) == 2 && item.ReportSize is >= 1 and <= 32 &&
        (ulong)item.Position + (uint)item.ReportSize <= (uint)length * 8 &&
        (item.Usage is >= 0x10030 and <= 0x10035 or 0x10039 or 0x200c4 or 0x200c5 || Button(item.Usage) != 0);

    private static InputGamePadButtons Button(uint usage) => usage switch
    {
        0x10090 => InputGamePadButtons.DPadUp, 0x10091 => InputGamePadButtons.DPadDown,
        0x10092 => InputGamePadButtons.DPadRight, 0x10093 => InputGamePadButtons.DPadLeft,
        0x90001 => InputGamePadButtons.A, 0x90002 => InputGamePadButtons.B,
        0x90003 => InputGamePadButtons.X, 0x90004 => InputGamePadButtons.Y,
        0x90005 => InputGamePadButtons.LeftShoulder, 0x90006 => InputGamePadButtons.RightShoulder,
        0x90009 => InputGamePadButtons.Back, 0x9000a => InputGamePadButtons.Start,
        0x9000b => InputGamePadButtons.LeftStick, 0x9000c => InputGamePadButtons.RightStick, _ => 0
    };

    internal static InputGamePadButtons Hat(int value)
    {
        InputGamePadButtons buttons = 0;
        if (value is 0 or 1 or 7) buttons |= InputGamePadButtons.DPadUp;
        if (value is 1 or 2 or 3) buttons |= InputGamePadButtons.DPadRight;
        if (value is 3 or 4 or 5) buttons |= InputGamePadButtons.DPadDown;
        if (value is 5 or 6 or 7) buttons |= InputGamePadButtons.DPadLeft;
        return buttons;
    }

    [DllImport("libc")] private static extern int open(string path, int flags);
    [DllImport("libc")] private static extern int ioctl(int fd, nuint request, out int value);
    [DllImport("libc", SetLastError = true)] private static extern nint read(int fd, byte* data, nuint length);
    [DllImport("libc")] private static extern int close(int fd);
    [DllImport(Lib)] private static extern nint hid_get_report_desc(int fd);
    [DllImport(Lib)] private static extern int hid_report_size(nint descriptor, int kind, int id);
    [DllImport(Lib)] private static extern nint hid_start_parse(nint descriptor, int kindMask, int id);
    [DllImport(Lib)] private static extern int hid_get_item(nint parser, out HidItem item);
    [DllImport(Lib)] private static extern int hid_get_data(byte* data, in HidItem item);
    [DllImport(Lib)] private static extern void hid_end_parse(nint parser);
    [DllImport(Lib)] private static extern void hid_dispose_report_desc(nint descriptor);
}
