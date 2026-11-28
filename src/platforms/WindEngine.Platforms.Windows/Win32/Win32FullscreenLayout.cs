namespace WindEngine.Platforms.Windows
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Runtime.InteropServices;

    internal readonly record struct Win32FullscreenLayout(Win32Native.RECT Bounds, int ExtraWidth, int ExtraHeight)
    {
        internal readonly record struct Monitor(Win32Native.RECT Bounds, int RefreshRate);
        public static Win32FullscreenLayout Capture(IntPtr window)
        {
            IntPtr target = Win32Native.MonitorFromWindow(window, Win32Native.MONITOR_DEFAULTTONEAREST);
            List<Monitor> monitors = [];
            int targetIndex = -1;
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

                if (monitor == target)
                {
                    targetIndex = monitors.Count;
                }

                int refreshRate = 0;
                IntPtr displayDc = Win32Native.CreateDC("DISPLAY", info.szDevice, null, IntPtr.Zero);
                if (displayDc != IntPtr.Zero)
                {
                    refreshRate = Win32Native.GetDeviceCaps(displayDc, Win32Native.VREFRESH);
                    Win32Native.DeleteDC(displayDc);
                }

                monitors.Add(new Monitor(info.rcMonitor, refreshRate));
                return true;
            };
            if (!Win32Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero) || targetIndex < 0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot query the fullscreen monitor layout.");
            }

            return Calculate(monitors, targetIndex);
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
