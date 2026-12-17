using static Libnx.Nx;
using NX = Libnx;

namespace WindEngine.Platforms.Switch.Homebrew;

internal static unsafe partial class SwitchNative
{
    private static readonly Lock motorGate = new();
    private static readonly Motor[] motors = [new(), new(), new(), new()];
    private static Thread rumbleWorker;
    private static volatile bool stopping;

    private sealed class Motor
    {
        internal int Id;
        internal uint Style;
        internal long Deadline;
        internal float Low, High;
        internal bool Changed, DeviceChanged;
        private readonly NX.HidVibrationDeviceHandle[] handles = new NX.HidVibrationDeviceHandle[2];
        private int count;
        private bool running;

        internal void Apply(bool focused)
        {
            if (DeviceChanged || !focused || Environment.TickCount64 >= Deadline)
            {
                if (running)
                {
                    for (int i = 0; i < count; i++) Send(handles[i], 0);
                    running = false;
                }
                if (DeviceChanged) count = 0;
                DeviceChanged = false;
                if (!focused || Environment.TickCount64 >= Deadline)
                {
                    Changed = false;
                    return;
                }
            }
            if (!Changed || Style == 0) return;
            Changed = false;
            if (count == 0)
            {
                int required = (Style & (HidNpadStyleTag_NpadJoyLeft | HidNpadStyleTag_NpadJoyRight)) != 0 ? 1 : 2;
                fixed (NX.HidVibrationDeviceHandle* output = handles)
                    if (hidInitializeVibrationDevices(output, required, (NX.HidNpadIdType)Id, (NX.HidNpadStyleTag)Style) != 0)
                        return;
                count = required;
            }
            running = true;
            for (int i = 0; i < count; i++)
            {
                float strength = count == 1 ? Math.Max(Low, High) : i == 0 ? Low : High;
                if (!Send(handles[i], strength)) { Deadline = 0; break; }
            }
        }

        private static bool Send(NX.HidVibrationDeviceHandle device, float strength)
        {
            NX.HidVibrationValue value = new() { amp_low = strength, freq_low = 160, amp_high = strength, freq_high = 320 };
            uint result = hidSendVibrationValue(device, &value);
            if (result != 0) Console.Error.WriteLine($"[WIND-NX] vibration.error={result}");
            return result == 0;
        }
    }

    private static void StartRumble()
    {
        stopping = false;
        rumbleWorker = new Thread(() =>
        {
            while (true)
            {
                lock (motorGate)
                {
                    bool exit = stopping;
                    bool focused = !exit && (uint)appletGetFocusState() == AppletFocusState_InFocus;
                    foreach (var motor in motors) motor.Apply(focused);
                    if (exit) return;
                }
                Thread.Sleep(10);
            }
        }) { IsBackground = true, Name = "Switch controller vibration" };
        rumbleWorker.Start();
    }

    private static void UpdateMotorDevice(int slot, int id, uint style)
    {
        lock (motorGate)
        {
            var motor = motors[slot];
            if (motor.Id == id && motor.Style == style) return;
            motor.Id = id;
            motor.Style = style;
            motor.Deadline = 0;
            motor.DeviceChanged = true;
            motor.Changed = false;
        }
    }

    internal static bool SetMotors(int id, int milliseconds, float low, float high)
    {
        lock (motorGate)
        {
            foreach (var motor in motors)
            {
                if (stopping || motor.Id != id || motor.Style == 0) continue;
                motor.Deadline = Environment.TickCount64 + Math.Clamp(milliseconds, 0, 5000);
                motor.Low = low;
                motor.High = high;
                motor.Changed = true;
                return true;
            }
            return false;
        }
    }

    private static void StopMotors()
    {
        for (int i = 0; i < motors.Length; i++) UpdateMotorDevice(i, -1, 0);
    }

    private static void StopRumble()
    {
        stopping = true;
        rumbleWorker.Join();
        rumbleWorker = null;
    }
}
