namespace WindEngine.Platforms.Windows
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Runtime.InteropServices;

    internal readonly record struct Win32FullscreenLayout(Win32Native.RECT Bounds, int ExtraWidth, int ExtraHeight)
    {
        public string DisplayName { get; init; }

        internal readonly record struct Monitor(IntPtr Handle, Win32Native.MONITORINFOEX Info, int RefreshRate)
        {
            public Win32Native.RECT Bounds => Info.rcMonitor;
            public WindowsDisplay ToDisplay() => new(Info.szDevice, Bounds.left, Bounds.top,
                Bounds.Width, Bounds.Height, RefreshRate, (Info.dwFlags & 1) != 0);
        }

        public static List<Monitor> Enumerate()
        {
            List<Monitor> monitors = [];
            Win32Native.MonitorEnumProc callback = (IntPtr monitor, IntPtr dc, ref Win32Native.RECT rect, IntPtr data) =>
            {
                Win32Native.MONITORINFOEX info = new()
                {
                    cbSize = Marshal.SizeOf<Win32Native.MONITORINFOEX>()
                };
                if (!Win32Native.GetMonitorInfo(monitor, ref info))
                {
                    return true;
                }

                int refreshRate = 0;
                IntPtr displayDc = Win32Native.CreateDC("DISPLAY", info.szDevice, null, IntPtr.Zero);
                if (displayDc != IntPtr.Zero)
                {
                    refreshRate = Win32Native.GetDeviceCaps(displayDc, Win32Native.VREFRESH);
                    Win32Native.DeleteDC(displayDc);
                }

                monitors.Add(new Monitor(monitor, info, refreshRate));
                return true;
            };
            if (!Win32Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot query the fullscreen monitor layout.");
            }

            return monitors;
        }

        public static Monitor FindByName(List<Monitor> monitors, string name) =>
            monitors.Find(monitor => string.Equals(monitor.Info.szDevice, name, StringComparison.OrdinalIgnoreCase));

        public static Win32Native.RECT CurrentBounds(IntPtr window) => GetCurrentMonitor(window).rcMonitor;

        private static Win32Native.MONITORINFOEX GetCurrentMonitor(IntPtr window)
        {
            IntPtr handle = Win32Native.MonitorFromWindow(window, Win32Native.MONITOR_DEFAULTTONEAREST);
            Win32Native.MONITORINFOEX info = new() { cbSize = Marshal.SizeOf<Win32Native.MONITORINFOEX>() };
            if (handle != IntPtr.Zero && Win32Native.GetMonitorInfo(handle, ref info))
                return info;

            return new() { rcMonitor = new() { right = Math.Max(1, Win32Native.GetSystemMetrics(0)), bottom = Math.Max(1, Win32Native.GetSystemMetrics(1)) } };
        }

        public static Win32FullscreenLayout Capture(IntPtr window, string displayName, bool composited)
        {
            var current = GetCurrentMonitor(window);
            if (!composited && string.IsNullOrEmpty(displayName))
                return new(current.rcMonitor, 0, 0) { DisplayName = current.szDevice };

            return Select(Enumerate(), current, displayName, composited);
        }

        internal static Win32FullscreenLayout Select(List<Monitor> monitors, Win32Native.MONITORINFOEX current,
            string displayName, bool composited)
        {
            int index = monitors.FindIndex(monitor => string.Equals(monitor.Info.szDevice, displayName, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                index = monitors.FindIndex(monitor => string.Equals(monitor.Info.szDevice, current.szDevice, StringComparison.OrdinalIgnoreCase));
            if (composited && index >= 0)
                return Calculate(monitors, index) with { DisplayName = monitors[index].Info.szDevice };

            var info = index >= 0 ? monitors[index].Info : current;
            return new(info.rcMonitor, 0, 0) { DisplayName = info.szDevice };
        }

        internal static Win32FullscreenLayout Calculate(IReadOnlyList<Monitor> monitors, int targetIndex)
        {
            // 参考 Godot 的非独占全屏：扩出 2 个物理像素，优先避开相邻显示器。
            // https://github.com/godotengine/godot/pull/88852
            Monitor target = monitors[targetIndex];
            Win32Native.RECT bounds = target.Bounds;
            bool below = false;
            bool right = false;
            int belowRefreshDifference = 0;
            int rightRefreshDifference = 0;
            for (int i = 0; i < monitors.Count; i++)
            {
                if (i == targetIndex)
                {
                    continue;
                }

                Monitor other = monitors[i];
                int difference = target.RefreshRate > 1 && other.RefreshRate > 1 ? Math.Abs(target.RefreshRate - other.RefreshRate) : int.MaxValue;
                if (Math.Abs((long)other.Bounds.top - bounds.bottom) <= 5 && other.Bounds.left < bounds.right && bounds.left < other.Bounds.right)
                {
                    below = true;
                    belowRefreshDifference = Math.Max(belowRefreshDifference, difference);
                }

                if (Math.Abs((long)other.Bounds.left - bounds.right) <= 5 && other.Bounds.top < bounds.bottom && bounds.top < other.Bounds.bottom)
                {
                    right = true;
                    rightRefreshDifference = Math.Max(rightRefreshDifference, difference);
                }
            }

            bool expandDown = !below || (right && belowRefreshDifference <= rightRefreshDifference);
            return new Win32FullscreenLayout(bounds, expandDown ? 0 : 2, expandDown ? 2 : 0);
        }

        public void ApplyRegion(IntPtr window)
        {
            IntPtr region = Win32Native.CreateRectRgn(0, 0, Bounds.Width, Bounds.Height);
            if (region == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot create the fullscreen window region.");
            }

            if (Win32Native.SetWindowRgn(window, region, true) == 0)
            {
                int error = Marshal.GetLastWin32Error();
                Win32Native.DeleteObject(region);
                throw new Win32Exception(error, "Cannot apply the fullscreen window region.");
            }
            // 成功后区域句柄归 Windows 所有，不再由调用方释放。
        }

        public static void ClearRegion(IntPtr window)
        {
            if (Win32Native.SetWindowRgn(window, IntPtr.Zero, true) == 0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot restore the window region.");
            }
        }
    }
}
