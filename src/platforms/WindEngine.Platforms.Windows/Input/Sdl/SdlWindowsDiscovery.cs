namespace WindEngine.Platforms.Windows.Input.Sdl
{
    using System;
    using System.Runtime.InteropServices;

    // SDL_windowsjoystick.c 的两次延迟通知和 SDL_hidapi.c 的 change counter。
    // 复用客户端已有的 Win32 消息窗口；WndProc 只递增计数，绝不枚举或打开设备。
    internal sealed unsafe class SdlWindowsDiscovery : IDisposable
    {
        internal const uint DeviceChangeMessage = 0x0219;
        private readonly object gate = new();
        private nint registration;
        private bool disposed;
        private long windowsRevision = 1;
        private long hidRevision = 1;
        private long firstNotification;
        private long secondNotification;
        private long nextHidFallback;
        internal bool NotificationsAvailable { get; private set; }

        internal SdlWindowsDiscovery()
        {
        }

        // 为通知计时测试注入注册结果，不创建窗口或调用系统设备 API。
        internal SdlWindowsDiscovery(bool notificationsAvailable)
        {
            NotificationsAvailable = notificationsAvailable;
        }

        internal void Initialize(nint window)
        {
            lock (this.gate)
            {
                if (this.disposed || this.registration != 0)
                {
                    return;
                }

                DeviceInterface filter = new()
                {
                    Size = (uint)sizeof(DeviceInterface),
                    Type = 5
                };
                // HIDAPI 监听所有接口；Switch 2 的 WinUSB 接口也需要通知。
                this.registration = RegisterDeviceNotificationW(window, &filter, 4);
                NotificationsAvailable = this.registration != 0;
            }
        }

        internal void OnDeviceChange(nint reason, nint data)
        {
            if ((reason != 0x8000 && reason != 0x8004) || data == 0 || ((uint*)data)[1] != 5)
            {
                return;
            }

            Signal(Environment.TickCount64);
        }

        internal void Signal(long now)
        {
            lock (this.gate)
            {
                if (this.disposed)
                {
                    return;
                }

                this.hidRevision++;
                this.windowsRevision++;
                // SetTimer 的同 ID 重设语义：重复通知重新计时，不保持旧的最早期限。
                this.firstNotification = now + 300;
                this.secondNotification = now + 2000;
            }
        }

        internal (long Windows, long Hid) Read(long now)
        {
            lock (this.gate)
            {
                if (this.firstNotification != 0 && now >= this.firstNotification)
                {
                    this.firstNotification = 0;
                    this.windowsRevision++;
                }

                if (this.secondNotification != 0 && now >= this.secondNotification)
                {
                    this.secondNotification = 0;
                    this.windowsRevision++;
                }

                if (!NotificationsAvailable && now >= this.nextHidFallback)
                {
                    this.nextHidFallback = now + 3000;
                    this.hidRevision++;
                }

                return (this.windowsRevision, this.hidRevision);
            }
        }

        public void Dispose()
        {
            lock (this.gate)
            {
                if (this.disposed)
                {
                    return;
                }

                this.disposed = true;
                if (this.registration != 0)
                {
                    _ = UnregisterDeviceNotification(this.registration);
                    this.registration = 0;
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DeviceInterface
        {
            internal uint Size, Type, Reserved;
            internal Guid Class;
            internal char Name;
        }

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern nint RegisterDeviceNotificationW(nint recipient, DeviceInterface* filter, uint flags);
        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterDeviceNotification(nint registration);
    }
}
