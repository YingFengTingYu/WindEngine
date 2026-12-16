using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ILBackport.Desktop;
using WindEngine.Input;

namespace WindEngine.Platforms.Windows.Legacy
{
    // Use the native slot + 1 as a stable device ID even when intermediate slots are vacant.
    internal sealed class XInputPads : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct State
        {
            internal uint Packet;
            internal ushort Buttons;
            internal byte LT, RT;
            internal short LX, LY, RX, RY;

            private static float Axis(short value) => value / (value < 0 ? 32768f : 32767f);
            internal InputGamePadState Decode(int slot) => new(slot + 1,
                (InputGamePadButtons)(Buttons & 0xf3ff), new InputPoint(Axis(LX), Axis(LY)),
                LT / 255f, RT / 255f, new InputPoint(Axis(RX), Axis(RY)));
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Motors { internal ushort Low, High; }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate uint ReadState(int slot, out State state);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate uint WriteState(int slot, ref Motors motors);

        private readonly ReadState read;
        private readonly WriteState write;
        private readonly bool[] connected = new bool[InputGamePadFrame.Capacity];
        private readonly GamepadVibrationTimer[] timers = new GamepadVibrationTimer[InputGamePadFrame.Capacity];
        private IntPtr module;
        private long nextScan;
        private bool active = true, disposed;

        internal XInputPads()
        {
            foreach (string name in new[] { "xinput1_4.dll", "xinput1_3.dll", "xinput9_1_0.dll" })
            {
                if (!SystemLibrary.TryLoad(name, out var library)) continue;
                try
                {
                    if (!SystemLibrary.TryGetExport(library, "XInputGetState", out var get) ||
                        !SystemLibrary.TryGetExport(library, "XInputSetState", out var set)) continue;
                    read = (ReadState)Marshal.GetDelegateForFunctionPointer(get, typeof(ReadState));
                    write = (WriteState)Marshal.GetDelegateForFunctionPointer(set, typeof(WriteState));
                    module = library;
                    break;
                }
                finally { if (module == IntPtr.Zero) SystemLibrary.Free(library); }
            }
        }

        internal XInputPads(ReadState read, WriteState write) { this.read = read; this.write = write; }
        internal bool Available => !disposed && read != null;

        internal InputGamePadFrame Poll()
        {
            InputGamePadFrame frame = default;
            if (!Available || !active) return frame;
            long now = Stopwatch.GetTimestamp();
            bool scan = now >= nextScan;
            if (scan) nextScan = now + Stopwatch.Frequency;
            for (int i = 0; i < connected.Length; i++)
            {
                if (!connected[i] && !scan) continue;
                if (read(i, out var state) != 0)
                {
                    if (connected[i]) Stop(i);
                    continue;
                }
                connected[i] = true;
                frame.SetSlot(i, state.Decode(i));
            }
            return frame;
        }

        internal GamepadCapabilities Capabilities(InputGamePadState state)
        {
            int slot = state.DeviceId - 1;
            if (!state.IsConnected || state.IsKeyboard || (uint)slot >= connected.Length || !connected[slot]) return default;
            return new GamepadCapabilities(true, "XInput #" + state.DeviceId, GamepadRumble.DualMotor,
                (InputGamePadButtons)0xf3ff, GamepadAxes.All);
        }

        private static ushort Strength(float value) =>
            !(value > 0) ? (ushort)0 : value >= 1 ? ushort.MaxValue : (ushort)(value * ushort.MaxValue + 0.5f);

        private bool Send(int id, float low, float high)
        {
            Motors motors = new() { Low = Strength(low), High = Strength(high) };
            return write(id - 1, ref motors) == 0;
        }

        internal bool Vibrate(int id, float low, float high, TimeSpan duration)
        {
            int slot = id - 1;
            if (disposed || !active || (uint)slot >= connected.Length || !connected[slot]) return false;
            timers[slot] ??= new GamepadVibrationTimer(Send);
            return timers[slot].SetVibration(id, low, high, duration);
        }

        private void Stop(int slot)
        {
            connected[slot] = false;
            timers[slot]?.Dispose();
            timers[slot] = null;
        }

        internal void SetActive(bool value)
        {
            active = value;
            nextScan = 0;
            if (!value)
                for (int i = 0; i < connected.Length; i++) Stop(i);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            // Timer.Dispose serializes with in-flight callbacks before unloading XInput.
            SetActive(false);
            if (module != IntPtr.Zero) SystemLibrary.Free(module);
            module = IntPtr.Zero;
        }
    }
}
