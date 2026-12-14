using WindEngine.Input;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.FreeBSD;

/// <summary>Discovers and samples kernel gamepad nodes, without SDL, libudev or an input grab.</summary>
internal sealed unsafe class EvdevGamepads(string directory = "/dev/input") : IDisposable
{
    private readonly Device[] slots = new Device[InputGamePadFrame.Capacity];
    private long nextScan;
    private int nextId;
    internal static bool IsSupported => RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.Arm64;
    internal static int OpenFlags => 0x00100000 | 0x04 | 0x0100;
    public InputGamePadFrame Frame { get; private set; }

    public void Update(bool publish)
    {
        // All supported architectures use the FreeBSD ioctl encoding and 64-bit timeval ABI.
        if (!IsSupported) return;
        InputGamePadFrame frame = default;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] is not { } device) continue;
            if (!device.Poll())
            {
                device.Dispose();
                slots[i] = null;
                nextScan = 0;
            }
        }

        long now = Stopwatch.GetTimestamp();
        if (now >= nextScan && Array.IndexOf(slots, null) >= 0)
        {
            nextScan = now + Stopwatch.Frequency;
            try
            {
                foreach (string path in Directory.GetFiles(directory, "event*").OrderBy(static path => path, StringComparer.Ordinal))
                {
                    if (Array.Exists(slots, d => d?.Path == path)) continue;
                    int free = Array.IndexOf(slots, null);
                    if (free < 0) break;
                    if (Device.Open(path, nextId + 1) is not { } device) continue;
                    slots[free] = device;
                    nextId++;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        if (publish)
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] is { } device) frame.SetSlot(i, device.State);
        Frame = frame;
    }

    public GamepadCapabilities Capabilities(InputGamePadState state) =>
        !state.IsConnected || state.IsKeyboard ? default :
        Array.Find(slots, d => d?.State.DeviceId == state.DeviceId)?.Capabilities ?? default;

    public void Dispose()
    {
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i]?.Dispose();
            slots[i] = null;
        }
        Frame = default;
    }

    private sealed class Device(string path, int fd, int id, string name, EvdevMapping mapping) : IDisposable
    {
        private readonly byte[] keys = new byte[EvdevMapping.KeyBytes];
        private readonly EvdevAxis[] axes = new EvdevAxis[EvdevMapping.AxisCount];
        private bool dropped;
        public string Path { get; } = path;
        public InputGamePadState State { get; private set; }
        public GamepadCapabilities Capabilities => new(true, name, GamepadRumble.None,
            mapping.CapableButtons, mapping.CapableAxes);

        public static Device Open(string path, int id)
        {
            int fd = Native.open(path, OpenFlags); // O_RDONLY | O_CLOEXEC | O_NONBLOCK | O_NOFOLLOW
            if (fd < 0) return null;
            Device device = null;
            try
            {
                var keys = new byte[EvdevMapping.KeyBytes];
                var axes = new byte[EvdevMapping.AxisCount / 8];
                InputId identity = default;
                if (!Query(fd, 0x21, keys) || !Get(fd, 0x02, &identity, sizeof(InputId))) return null;
                var name = new byte[256];
                Query(fd, 0x06, name);
                int end = Array.IndexOf(name, (byte)0);
                string label = System.Text.Encoding.UTF8.GetString(name.AsSpan(0, end < 0 ? name.Length : end));
                Query(fd, 0x23, axes); // Digital-only devices can have no absolute axes.
                var mapping = EvdevMapping.Create(label, identity.Bus, identity.Vendor, identity.Product, identity.Version, keys, axes);
                if (mapping == null) return null;
                var candidate = new Device(path, fd, id, label, mapping);
                if (!candidate.Refresh()) return null;
                return device = candidate;
            }
            finally { if (device == null) Native.close(fd); }
        }

        public bool Poll()
        {
            InputEvent* buffer = stackalloc InputEvent[32];
            bool refresh = false;
            // A busy device cannot monopolize the owner loop. Query the kernel for current state
            // after complete reports rather than replaying potentially dropped event deltas.
            for (int batch = 0; batch < 4; batch++)
            {
                nint bytes = Native.read(fd, buffer, (nuint)(32 * sizeof(InputEvent)));
                if (bytes == -1)
                {
                    int error = FreeBSDInterop.LastError();
                    if (error == 4) continue; // EINTR
                    if (error == 35) break;   // EAGAIN
                    return false;
                }
                if (bytes == 0 || bytes % sizeof(InputEvent) != 0) return false;
                for (int i = 0; i < bytes / sizeof(InputEvent); i++)
                {
                    if (buffer[i].Type != 0) continue; // EV_SYN
                    switch (buffer[i].Code)
                    {
                        case 0: dropped = false; refresh = true; break; // SYN_REPORT
                        case 3: dropped = true; break;                  // SYN_DROPPED
                    }
                }
            }
            return !refresh || dropped || Refresh();
        }

        private bool Refresh()
        {
            BclCompat.Clear(keys);
            if (!Query(fd, 0x18, keys)) return false; // EVIOCGKEY
            var usedAxes = mapping.UsedAxes;
            for (int i = 0; i < usedAxes.Length; i++)
            {
                int axis = BclCompat.ReadAt(usedAxes, i);
                EvdevAxis info = default;
                if (!Get(fd, 0x40 + axis, &info, sizeof(EvdevAxis))) return false;
                axes[axis] = info;
            }
            State = mapping.Read(id, keys, axes);
            return true;
        }

        public void Dispose() => Native.close(fd);
    }

    private static bool Query(int fd, int command, byte[] data)
    {
        fixed (byte* buffer = data) return Get(fd, command, buffer, data.Length);
    }

    private static bool Get(int fd, int command, void* buffer, int size) =>
        Native.ioctl(fd, ReadRequest(command, size), buffer) >= 0;

    internal static nuint ReadRequest(int command, int size) => 0x40004500u | ((uint)size << 16) | (uint)command;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct InputId(ushort Bus, ushort Vendor, ushort Product, ushort Version);

    [StructLayout(LayoutKind.Sequential)]
    private struct InputEvent
    {
        // FreeBSD amd64 and arm64 encode these timeval slots as 64-bit.
        public nuint Seconds, Microseconds;
        public ushort Type, Code;
        public int Value;
    }

    private static class Native
    {
        [DllImport("libc.so.7")] internal static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
        [DllImport("libc.so.7")] internal static extern int close(int fd);
        [DllImport("libc.so.7", SetLastError = true)] internal static extern nint read(int fd, void* buffer, nuint bytes);
        [DllImport("libc.so.7")] internal static extern int ioctl(int fd, nuint request, void* buffer);
    }
}
