using WindEngine.Input;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Linux;

/// <summary>Discovers and samples kernel gamepad nodes, without SDL, libudev or an input grab.</summary>
internal sealed unsafe class EvdevGamepads(string directory = "/dev/input") : IDisposable
{
    private readonly Device[] slots = new Device[InputGamePadFrame.Capacity];
    private long nextScan;
    private int nextId;
    private bool wasPublishing;
    internal static bool IsSupported => RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.Arm64 or Architecture.Arm;
    internal static int OpenFlags => 0x80000 | 0x800 | (RuntimeInformation.ProcessArchitecture == Architecture.X64 ? 0x20000 : 0x8000);
    internal static nuint UploadEffectRequest => 0x40004580u | ((nuint)sizeof(FfEffect) << 16);
    public InputGamePadFrame Frame { get; private set; }

    public void Update(bool publish)
    {
        // All supported architectures use the asm-generic ioctl encoding.
        if (!IsSupported) return;
        InputGamePadFrame frame = default;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] is not { } device) continue;
            if (!publish && wasPublishing) device.SetRumble(0, 0, TimeSpan.Zero);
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
                foreach (string path in Directory.GetFiles(directory, "event*").OrderBy(path => path, StringComparer.Ordinal))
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
        wasPublishing = publish;
    }

    public GamepadCapabilities Capabilities(InputGamePadState state) =>
        !state.IsConnected || state.IsKeyboard ? default :
        Array.Find(slots, d => d?.State.DeviceId == state.DeviceId)?.Capabilities ?? default;

    public bool SetRumble(int id, float strong, float weak, TimeSpan duration)
    {
        if (!wasPublishing) return false;
        return Array.Find(slots, d => d?.State.DeviceId == id)?.SetRumble(strong, weak, duration) ?? false;
    }

    public void Dispose()
    {
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i]?.Dispose();
            slots[i] = null;
        }
        Frame = default;
    }

    private sealed class Device(string path, int fd, int id, string name, EvdevMapping mapping, bool canRumble) : IDisposable
    {
        private readonly byte[] keys = new byte[EvdevMapping.KeyBytes];
        private readonly EvdevAxis[] axes = new EvdevAxis[EvdevMapping.AxisCount];
        private bool dropped;
        private short effectId = -1;
        public string Path { get; } = path;
        public InputGamePadState State { get; private set; }
        public GamepadCapabilities Capabilities => new(true, name, canRumble ? GamepadRumble.DualMotor : GamepadRumble.None,
            mapping.CapableButtons, mapping.CapableAxes);

        public static Device Open(string path, int id)
        {
            int flags = OpenFlags; // CLOEXEC | NONBLOCK | NOFOLLOW
            int fd = Native.open(path, flags | 2); // O_RDWR for force feedback
            bool writable = fd >= 0;
            if (!writable) fd = Native.open(path, flags);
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
                var effects = new byte[16];
                bool rumble = writable && Query(fd, 0x35, effects) && EvdevMapping.Bit(effects, 0x50);
                var candidate = new Device(path, fd, id, label, mapping, rumble);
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
                    int error = Marshal.GetLastWin32Error();
                    if (error == 4) continue; // EINTR
                    if (error == 11) break;   // EAGAIN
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
            Array.Clear(keys, 0, keys.Length);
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

        public bool SetRumble(float strong, float weak, TimeSpan duration)
        {
            if (!canRumble) return false;
            ushort a = Strength(strong), b = Strength(weak);
            if (duration <= TimeSpan.Zero || (a == 0 && b == 0))
                return effectId < 0 || WriteEffect(0);

            FfEffect effect = new()
            {
                Type = 0x50, // FF_RUMBLE
                Id = effectId,
                Milliseconds = (ushort)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 1, ushort.MaxValue),
                Data = new() { Strong = a, Weak = b }
            };
            if (Native.ioctl(fd, UploadEffectRequest, &effect) < 0 || effect.Id < 0) return false;
            effectId = effect.Id;
            return WriteEffect(1);
        }

        private bool WriteEffect(int play)
        {
            InputEvent ev = new() { Type = 0x15, Code = (ushort)effectId, Value = play }; // EV_FF
            return Native.write(fd, &ev, (nuint)sizeof(InputEvent)) == sizeof(InputEvent);
        }

        private static ushort Strength(float value) =>
            float.IsNaN(value) ? (ushort)0 : (ushort)MathF.Round(Math.Clamp(value, 0, 1) * ushort.MaxValue);

        public void Dispose()
        {
            if (effectId >= 0) WriteEffect(0);
            // The kernel removes effects owned by this file descriptor when it closes.
            Native.close(fd);
        }
    }

    private static bool Query(int fd, int command, byte[] data)
    {
        fixed (byte* buffer = data) return Get(fd, command, buffer, data.Length);
    }

    private static bool Get(int fd, int command, void* buffer, int size) =>
        Native.ioctl(fd, (nuint)(0x80004500u | ((uint)size << 16) | (uint)command), buffer) >= 0;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct InputId(ushort Bus, ushort Vendor, ushort Product, ushort Version);

    [StructLayout(LayoutKind.Sequential)]
    private struct InputEvent
    {
        // evdev keeps these kernel ABI slots native-width even when libc time_t is 64-bit.
        public nuint Seconds, Microseconds;
        public ushort Type, Code;
        public int Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FfEffect
    {
        public ushort Type;
        public short Id;
        public ushort Direction, TriggerButton, TriggerInterval, Milliseconds, Delay;
        public FfEffectData Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct FfEffectData
    {
        [FieldOffset(0)] public ushort Strong;
        [FieldOffset(2)] public ushort Weak;
        // ff_periodic_effect is the largest member and determines union size and alignment.
        [FieldOffset(0)] public FfPeriodicEffect Periodic;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FfPeriodicEffect
    {
        public ushort Waveform, Period;
        public short Magnitude, Offset;
        public ushort Phase, AttackLength, AttackLevel, FadeLength, FadeLevel;
        public uint CustomLength;
        public nint CustomData;
    }

    private static class Native
    {
        [DllImport("libc")] internal static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
        [DllImport("libc")] internal static extern int close(int fd);
        [DllImport("libc", SetLastError = true)] internal static extern nint read(int fd, void* buffer, nuint bytes);
        [DllImport("libc")] internal static extern nint write(int fd, void* buffer, nuint bytes);
        [DllImport("libc")] internal static extern int ioctl(int fd, nuint request, void* buffer);
    }
}
