namespace WindEngine.Platforms.Windows
{
    using WindEngine;
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;

    // SDL 的 Detect 与 Update 分离：通知改变设备清单，帧更新只读取已发现的接口。
    // 窗口/游戏线程仅消费快照；原生 COM/HID/XInput 的生命周期都属于 worker。
    internal sealed class SdlWindowsGamepad : IWindowsGamepad
    {
        private readonly object gate = new();
        private readonly AutoResetEvent wake = new(false);
        private readonly SdlGamepadDevice[] reported = new SdlGamepadDevice[InputGamePadFrame.Capacity];
        private readonly nint window;
        private readonly SdlWindowsDiscovery discovery;
        private readonly Thread worker;
        private SdlGamepadFrame snapshots;
        private SdlGamepadSnapshot snapshot => snapshots[0];
        private long snapshotTime;
        private bool active = true;
        private bool disposed;
        private int generation;
        internal SdlWindowsGamepad(nint window, SdlWindowsDiscovery discovery)
        {
            this.window = window;
            this.discovery = discovery;
            this.worker = new(Run)
            {
                IsBackground = true,
                Name = "SDL Windows gamepads (C#)"
            };
            this.worker.Start();
        }

        public string MappingKey
        {
            get
            {
                lock (this.gate)
                {
                    return this.snapshot.MappingKey ?? "*";
                }
            }
        }

        public string DeviceName
        {
            get
            {
                lock (this.gate)
                {
                    return this.snapshot.Name ?? "Windows gamepad";
                }
            }
        }

        public bool SupportsVibration
        {
            get
            {
                lock (this.gate)
                {
                    return IsFresh && this.snapshot.SupportsRumble;
                }
            }
        }

        private bool IsFresh => !this.disposed && this.active && Environment.TickCount64 - this.snapshotTime < 500;

        public InputGamePadState GetState()
        {
            lock (this.gate)
            {
                return IsFresh ? this.snapshot.State : default;
            }
        }

        public SdlGamepadSnapshot GetSnapshot()
        {
            lock (this.gate)
            {
                return IsFresh ? this.snapshot : default;
            }
        }

        public SdlGamepadFrame GetSnapshots()
        {
            lock (this.gate)
            {
                return IsFresh ? this.snapshots : default;
            }
        }

        public void SetActive(bool value)
        {
            lock (this.gate)
            {
                if (this.disposed || this.active == value)
                {
                    return;
                }

                this.active = value;
                this.generation++;
                this.snapshots = default;
                foreach (var pad in reported) pad?.Vibration.Cancel();
                this.wake.Set();
            }
        }

        public void SetVibration(int id, TimeSpan duration) => SetVibration(id, 0.5f, 0.5f, duration);

        public bool SetVibration(int id, float low, float high, TimeSpan duration)
        {
            lock (gate)
            {
                if (disposed || (duration > TimeSpan.Zero && !IsFresh)) return false;
                for (int i = 0; i < reported.Length; i++)
                {
                    var pad = reported[i];
                    if (pad == null || !snapshots[i].SupportsRumble || snapshots[i].State.DeviceId != id) continue;
                    pad.Vibration.Request(id, duration, Environment.TickCount64, (ushort)(low * 65535), (ushort)(high * 65535));
                    wake.Set();
                    return true;
                }
                return false;
            }
        }

        public void StopVibration()
        {
            lock (this.gate)
            {
                if (!this.disposed)
                {
                    foreach (var pad in reported) pad?.Vibration.Cancel();
                    this.wake.Set();
                }
            }
        }

        public void Dispose()
        {
            lock (this.gate)
            {
                if (!this.disposed)
                {
                    this.disposed = true;
                    this.snapshots = default;
                    foreach (var pad in reported) pad?.Vibration.Cancel();
                    this.wake.Set();
                }
            }

            // 正常退出必须等停止包、输出线程和原生句柄完成清理，不能让后台线程随进程被截断。
            // 不持有 gate 等待；句柄仍由发起读取的输入线程释放，以兼容 XP CancelIo。
            if (Thread.CurrentThread != this.worker)
            {
                this.worker.Join();
            }
        }

        private void Run()
        {
            SdlXInputDriver xinput = null;
            SdlDirectInputDriver direct = null;
            SdlHidDriver hid = null;
            try
            {
                xinput = new();
                direct = new(this.window, xinput.Enabled);
                hid = new();
                long windowsRevision = 0, hidRevision = 0, nextXInputFallback = 0;
                var selected = new SdlGamepadDevice[InputGamePadFrame.Capacity];
                var available = new List<SdlGamepadDevice>();
                while (true)
                {
                    int readGeneration;
                    bool foreground;
                    lock (this.gate)
                    {
                        if (this.disposed)
                        {
                            break;
                        }

                        readGeneration = this.generation;
                        foreground = this.active;
                    }

                    long now = Environment.TickCount64;
                    foreach (var pad in selected) pad?.Vibration.Update(pad, pad.InstanceId, foreground && pad.State.IsConnected, now);
                    (long nextWindows, long nextHid) = this.discovery.Read(now);
                    bool hidChanged = false;
                    if (hidRevision != nextHid)
                    {
                        // 捕获开始枚举时的代次，扫描期间到来的通知下一轮继续处理。
                        hidRevision = nextHid;
                        try
                        {
                            hidChanged = hid.Detect();
                        }
                        catch (Exception)
                        {
                        }
                    }

                    if (windowsRevision != nextWindows || hidChanged)
                    {
                        windowsRevision = nextWindows;
                        try
                        {
                            direct.Detect(hid.Claims);
                        }
                        catch (Exception)
                        {
                        }

                        xinput.Detect(hid.Claims);
                    }

                    // SDL 的 XInput 1 秒探测仅在设备通知不可用时启用，槽位变化才更新 DirectInput。
                    if (!this.discovery.NotificationsAvailable && now >= nextXInputFallback)
                    {
                        nextXInputFallback = now + 1000;
                        if (xinput.Detect(hid.Claims))
                        {
                            try
                            {
                                direct.Detect(hid.Claims);
                            }
                            catch (Exception)
                            {
                            }
                        }
                    }

                    bool hidRemoved = hid.Update();
                    if (hidRemoved)
                    {
                        // SDL HIDAPI 在读取错误后使 change counter 失效，允许无需拔插重新发现。
                        hidRevision = 0;
                        try
                        {
                            direct.Detect(hid.Claims);
                            xinput.Detect(hid.Claims);
                        }
                        catch (Exception)
                        {
                        }
                    }

                    available.Clear();
                    xinput.Collect(available);
                    direct.Collect(available);
                    foreach (var device in available)
                    {
                        try { device.Update(); }
                        catch (Exception) { device.Remove(); }
                    }
                    hid.Collect(available);
                    for (int i = 0; i < selected.Length; i++)
                    {
                        if (selected[i] is { } pad && (pad.Disconnected || !available.Contains(pad))) selected[i] = null;
                    }
                    for (int i = 1; selected[0] == null && i < selected.Length; i++)
                    {
                        if (selected[i] == null) continue;
                        selected[0] = selected[i];
                        selected[i] = null;
                    }
                    SdlGamepadFrame result = default;
                    bool any = false;
                    for (int slot = 0; slot < selected.Length; slot++)
                    {
                        if (selected[slot] == null)
                        {
                            SdlGamepadDevice best = null;
                            foreach (var device in available)
                            {
                                if (!device.State.IsConnected || device.Removed || Array.IndexOf(selected, device) >= 0) continue;
                                if (best == null || device.Priority < best.Priority) best = device;
                            }
                            selected[slot] = best;
                        }
                        if (selected[slot] is { } pad)
                        {
                            result[slot] = new(pad.State, pad.MappingKey, pad.Name, pad.SupportsRumble, pad.SupportedButtons, pad.SupportedAxes);
                            any = true;
                        }
                    }
                    foreach (var old in reported)
                        if (old != null && Array.IndexOf(selected, old) < 0) old.Vibration.Detach();
                    lock (this.gate)
                    {
                        selected.CopyTo(reported, 0);
                        foreground = !this.disposed && this.active && readGeneration == this.generation;
                        this.snapshots = foreground ? result : default;
                        this.snapshotTime = Environment.TickCount64;
                    }

                    foreach (var pad in selected) pad?.Vibration.Update(pad, pad.InstanceId, foreground && pad.State.IsConnected, Environment.TickCount64);
                    this.wake.WaitOne(any ? 8 : 100);
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                foreach (var pad in reported) pad?.Vibration.Detach();
                DisposeDriver(hid);
                DisposeDriver(direct);
                DisposeDriver(xinput);
                lock (this.gate)
                {
                    this.disposed = true;
                    this.snapshots = default;
                    this.wake.Dispose();
                }
            }
        }

        private static void DisposeDriver(IDisposable driver)
        {
            try
            {
                driver?.Dispose();
            }
            catch (Exception)
            {
            }
        }
    }
}
