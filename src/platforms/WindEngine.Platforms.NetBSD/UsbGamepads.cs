using System.Diagnostics;
using System.Runtime.InteropServices;
using WindEngine.Input;

namespace WindEngine.Platforms.NetBSD;

/// <summary>Read-only access to generic game pads provided by NetBSD uhid(4).</summary>
internal sealed unsafe class UsbGamepads : IDisposable
{
    // USB_GET_REPORT_DESC, USB_GET_REPORT_ID, and read-only/nonblocking/no-follow/close-on-exec.
    internal const uint GetDescriptor = 0x44045515, GetReportId = 0x40045519;
    internal const int OpenFlags = 0x00400104;
    private readonly Device[] slots = new Device[InputGamePadFrame.Capacity];
    private int nextId;
    private long nextScan;
    public InputGamePadFrame Frame { get; private set; }

    public void Update(bool publish)
    {
        InputGamePadFrame frame = default;
        for (int i = 0; i < slots.Length; ++i)
        {
            if (slots[i] is not { } device || device.Poll()) continue;
            device.Dispose();
            slots[i] = null;
            nextScan = 0;
        }
        long now = Stopwatch.GetTimestamp();
        if (now >= nextScan && Array.IndexOf(slots, null) >= 0)
        {
            nextScan = now + Stopwatch.Frequency;
            try
            {
                foreach (string path in Directory.GetFiles("/dev", "uhid*").OrderBy(path => path, StringComparer.Ordinal))
                {
                    if (!int.TryParse(Path.GetFileName(path).Substring(4), out _) ||
                        Array.Exists(slots, slot => slot?.Path == path)) continue;
                    int free = Array.IndexOf(slots, null);
                    if (free < 0) break;
                    if (Device.TryOpen(path, nextId + 1) is not { } opened) continue;
                    slots[free] = opened;
                    ++nextId;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        if (publish)
            for (int i = 0; i < slots.Length; ++i)
                if (slots[i] is { } device) frame.SetSlot(i, device.State);
        Frame = frame;
    }

    public GamepadCapabilities Capabilities(InputGamePadState state) =>
        !state.IsConnected || state.IsKeyboard ? default :
        Array.Find(slots, device => device?.State.DeviceId == state.DeviceId)?.Capabilities ?? default;

    public void Dispose()
    {
        foreach (var device in slots) device?.Dispose();
        Array.Clear(slots, 0, slots.Length);
        Frame = default;
    }

    private sealed class Device(string path, int fd, int id, UsbGamepadLayout layout) : IDisposable
    {
        private readonly byte[] report = new byte[layout.ReportBytes];
        public string Path => path;
        public InputGamePadState State { get; private set; } = new(id, 0, default);
        public GamepadCapabilities Capabilities => new(true, "USB HID gamepad", GamepadRumble.None, layout.Buttons, layout.Axes);

        internal static Device TryOpen(string path, int id)
        {
            int fd = open(path, OpenFlags);
            if (fd < 0) return null;
            Device result = null;
            try
            {
                ReportDescriptor descriptor = default;
                int reportId = 0;
                if (ioctl(fd, GetDescriptor, &descriptor) != 0 || ioctl(fd, GetReportId, &reportId) != 0 ||
                    descriptor.Length is < 1 or > 1024 || reportId is < 0 or > 255) return null;
                var copy = new byte[descriptor.Length];
                Marshal.Copy((nint)descriptor.Bytes, copy, 0, copy.Length);
                if (UsbGamepadLayout.Parse(copy, reportId) is { } layout)
                    result = new Device(path, fd, id, layout);
                return result;
            }
            finally { if (result == null) close(fd); }
        }

        internal bool Poll()
        {
            fixed (byte* output = report)
            {
                // uhid nodes are already bound to one report ID; the read payload excludes the ID byte.
                for (int i = 0; i < 16; ++i)
                {
                    nint got = read(fd, output, (nuint)report.Length);
                    if (got == report.Length) State = layout.Read(report, id);
                    else if (got < 0 && NetBSDInterop.LastError() == Audio.NetBsdAudio.Interrupted) continue;
                    else if (got < 0 && NetBSDInterop.LastError() == Audio.NetBsdAudio.Again) break;
                    else return false;
                }
            }
            return true;
        }

        public void Dispose() => close(fd);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ReportDescriptor { internal int Length; internal fixed byte Bytes[1024]; }

    [DllImport(NetBSDInterop.LibC, SetLastError = true)]
    private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport(NetBSDInterop.LibC)]
    private static extern int ioctl(int fd, nuint request, void* argument);
    [DllImport(NetBSDInterop.LibC)]
    private static extern int close(int fd);
    [DllImport(NetBSDInterop.LibC, SetLastError = true)]
    private static extern nint read(int fd, void* buffer, nuint count);
}

internal sealed class UsbGamepadLayout
{
    private readonly Field[] fields;
    internal int ReportBytes { get; }
    internal InputGamePadButtons Buttons { get; }
    internal GamepadAxes Axes { get; }

    private UsbGamepadLayout(Field[] fields, int bits)
    {
        this.fields = fields;
        ReportBytes = (bits + 7) / 8;
        foreach (Field field in fields)
        {
            if (field.Usage == 0x10039) Buttons |= (InputGamePadButtons)0x0f;
            if (field.Usage is 0x10030 or 0x10031) Axes |= GamepadAxes.LeftStick;
            if (field.Usage is 0x10033 or 0x10034) Axes |= GamepadAxes.RightStick;
            Buttons |= Button(field.Usage);
        }
    }

    internal static UsbGamepadLayout Parse(byte[] descriptor, int selectedId)
    {
        if (descriptor.Length is < 1 or > 1024 || selectedId is < 0 or > 255) return null;
        List<Field> fields = [];
        List<uint> usages = [];
        Stack<Global> globals = new();
        Global global = default;
        uint? usageMin = null, usageMax = null;
        int depth = 0, gamepadDepth = 0, total = 0;
        for (int index = 0; index < descriptor.Length;)
        {
            int prefix = descriptor[index++];
            if (prefix == 0xfe)
            {
                if (index + 2 > descriptor.Length) return null;
                int length = descriptor[index];
                index += length + 2;
                if (index > descriptor.Length) return null;
                continue;
            }
            int count = prefix & 3;
            if (count == 3) count = 4;
            if (index + count > descriptor.Length) return null;
            uint raw = 0;
            for (int i = 0; i < count; ++i) raw |= (uint)descriptor[index++] << (i * 8);
            int signed = count == 0 ? 0 : (int)(raw << (32 - count * 8)) >> (32 - count * 8);
            int type = (prefix >> 2) & 3;
            int tag = prefix >> 4;
            if (type == 1)
            {
                switch (tag)
                {
                    case 0: global.Page = raw; break;
                    case 1: global.Min = signed; break;
                    case 2: global.Max = global.Min < 0 ? signed : raw; break;
                    case 7: if (raw > 32) return null; global.Size = (int)raw; break;
                    case 8: if (raw is 0 or > 255) return null; global.Id = (int)raw; break;
                    case 9: if (raw > 1024) return null; global.Count = (int)raw; break;
                    case 10: if (globals.Count >= 16) return null; globals.Push(global); break;
                    case 11: if (!globals.TryPop(out global)) return null; break;
                }
                continue;
            }
            if (type == 2)
            {
                uint usage = count == 4 ? raw : (global.Page << 16) | raw;
                if (tag == 0) usages.Add(usage);
                if (tag == 1) usageMin = usage;
                if (tag == 2) usageMax = usage;
                continue;
            }
            if (type != 0) continue;
            if (tag == 10)
            {
                if (++depth > 64) return null;
                if (depth == 1 && raw == 1 && usages.Count != 0 && usages[0] is 0x10004 or 0x10005)
                    gamepadDepth = depth;
            }
            else if (tag == 12)
            {
                if (depth <= 0) return null;
                if (gamepadDepth == depth) gamepadDepth = 0;
                --depth;
            }
            else if (tag == 8 && global.Id == selectedId)
            {
                if (global.Size == 0 || global.Count == 0) return null;
                int bits = global.Size * global.Count;
                if (total + bits > 4096) return null;
                if (gamepadDepth != 0 && (raw & 3) == 2)
                {
                    for (int i = 0; i < global.Count; ++i)
                    {
                        uint usage = i < usages.Count ? usages[i] : usageMin is uint min && usageMax is uint max && (ulong)min + (uint)i <= max ? min + (uint)i : 0;
                        if (usage is 0x10030 or 0x10031 or 0x10033 or 0x10034 or 0x10039 || Button(usage) != 0)
                            fields.Add(new(usage, total + global.Size * i, global.Size, global.Min, global.Max));
                    }
                }
                total += bits;
            }
            usages.Clear();
            usageMin = usageMax = null;
        }
        return depth == 0 && globals.Count == 0 && fields.Count != 0 ? new(fields.ToArray(), total) : null;
    }

    internal InputGamePadState Read(byte[] report, int id)
    {
        if (report.Length < ReportBytes) return default;
        InputGamePadButtons buttons = 0;
        float lx = 0, ly = 0, rx = 0, ry = 0;
        foreach (Field field in fields)
        {
            uint raw = 0;
            for (int i = 0; i < field.Size; ++i)
            {
                int bit = field.Offset + i;
                if ((report[bit >> 3] & (1 << (bit & 7))) != 0) raw |= 1u << i;
            }
            long value = field.Min < 0 ? (int)(raw << (32 - field.Size)) >> (32 - field.Size) : raw;
            float axis = field.Max > field.Min ?
                (float)(2 * Math.Clamp((double)(value - field.Min) / (field.Max - field.Min), 0, 1) - 1) : 0;
            switch (field.Usage)
            {
                case 0x10030: lx = axis; break;
                case 0x10031: ly = -axis; break;
                case 0x10033: rx = axis; break;
                case 0x10034: ry = -axis; break;
                case 0x10039: buttons |= Hat(value - field.Min); break;
                default: if (value != 0) buttons |= Button(field.Usage); break;
            }
        }
        return new(id, buttons, new InputPoint(lx, ly), rightStick: new InputPoint(rx, ry));
    }

    private static InputGamePadButtons Hat(long ordinal) => ordinal switch
    {
        0 => InputGamePadButtons.DPadUp,
        1 => InputGamePadButtons.DPadUp | InputGamePadButtons.DPadRight,
        2 => InputGamePadButtons.DPadRight,
        3 => InputGamePadButtons.DPadRight | InputGamePadButtons.DPadDown,
        4 => InputGamePadButtons.DPadDown,
        5 => InputGamePadButtons.DPadDown | InputGamePadButtons.DPadLeft,
        6 => InputGamePadButtons.DPadLeft,
        7 => InputGamePadButtons.DPadLeft | InputGamePadButtons.DPadUp,
        _ => 0
    };

    private static InputGamePadButtons Button(uint usage) => usage switch
    {
        0x90001 => InputGamePadButtons.A, 0x90002 => InputGamePadButtons.B,
        0x90003 => InputGamePadButtons.X, 0x90004 => InputGamePadButtons.Y,
        0x90005 => InputGamePadButtons.LeftShoulder, 0x90006 => InputGamePadButtons.RightShoulder,
        0x90007 => InputGamePadButtons.Back, 0x90008 => InputGamePadButtons.Start,
        0x90009 => InputGamePadButtons.LeftStick, 0x9000a => InputGamePadButtons.RightStick,
        _ => 0
    };

    private record struct Field(uint Usage, int Offset, int Size, long Min, long Max);
    private struct Global { internal uint Page; internal long Min, Max; internal int Size, Count, Id; }
}
