namespace WindEngine.Platforms.Windows.Input.Sdl
{
    using Microsoft.Win32.SafeHandles;
    using System;
    using System.Runtime.InteropServices;
    using System.Threading;

    // SDL_systimer.c 的 C# 适配；固定来源及许可见 Windows手柄输入.md / SDL-Input。
    // 高精度 waitable timer 可用时提交 100 ns 单位期限；旧系统动态选用基础 API。
    internal sealed unsafe class SdlWindowsDelay : IDisposable
    {
        private readonly SafeWaitHandle timer;
        private readonly nint setTimerEx;
        private readonly nint setTimer;
        internal SdlWindowsDelay()
        {
            nint module = GetModuleHandleW("kernel32.dll");
            nint createEx = GetProcAddress(module, "CreateWaitableTimerExW");
            nint create = GetProcAddress(module, "CreateWaitableTimerW");
            this.setTimerEx = GetProcAddress(module, "SetWaitableTimerEx");
            this.setTimer = GetProcAddress(module, "SetWaitableTimer");
            nint handle = 0;
            if (this.setTimerEx != 0 || this.setTimer != 0)
            {
                if (createEx != 0)
                {
                    handle = ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, nint>)createEx)(0, 0, 2, 0x1F0003);
                }
                else if (create != 0)
                {
                    handle = ((delegate* unmanaged[Stdcall]<nint, int, nint, nint>)create)(0, 1, 0);
                }
            }

            this.timer = new SafeWaitHandle(handle, true);
        }

        internal void DelayMicroseconds(int microseconds)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(microseconds);
            if (!this.timer.IsInvalid && !this.timer.IsClosed)
            {
                long due = -(long)microseconds * 10;
                nint handle = this.timer.DangerousGetHandle();
                bool set = this.setTimerEx != 0 && ((delegate* unmanaged[Stdcall]<nint, long*, int, nint, nint, nint, uint, int>)this.setTimerEx)(handle, &due, 0, 0, 0, 0, 0) != 0;
                if (!set && this.setTimer != 0)
                {
                    set = ((delegate* unmanaged[Stdcall]<nint, long*, int, nint, nint, int, int>)this.setTimer)(handle, &due, 0, 0, 0, 0) != 0;
                }

                if (set)
                {
                    _ = WaitForSingleObject(this.timer, uint.MaxValue);
                    return;
                }
            }

            // SDL 无可用 timer 时向下取整到毫秒，500 us 对应 Sleep(0)，不忙等。
            Thread.Sleep(microseconds / 1000);
        }

        public void Dispose() => this.timer.Dispose();
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern nint GetModuleHandleW(string name);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern nint GetProcAddress(nint module, string name);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);
    }
}
