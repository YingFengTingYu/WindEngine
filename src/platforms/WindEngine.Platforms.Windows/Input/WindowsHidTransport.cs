using WindEngine.Platforms.Windows.Input.Sdl;
namespace WindEngine.Platforms.Windows.Input
{
    using Microsoft.Win32.SafeHandles;
    using System;
    using System.Runtime.InteropServices;
    using System.Threading;

    internal interface IWindowsHidTransport : IDisposable
    {
        bool CanWrite => false;

        int Read(Span<byte> report, int timeoutMilliseconds);
        bool Write(ReadOnlySpan<byte> report);
        int PendingOutput => 0;

        bool TryBeginUpdate() => true;
        void EndUpdate()
        {
        }

        void FlushOutput()
        {
        }

        bool WriteOutput(ReadOnlySpan<byte> report, SdlHidOutputMerge merge = SdlHidOutputMerge.Report, Action<bool> completed = null)
        {
            bool result = Write(report);
            completed?.Invoke(result);
            return result;
        }
    }

    internal interface IWindowsHidFeatureTransport
    {
        bool CanWriteFeature => false;

        int GetFeature(Span<byte> report);
        bool SetFeature(Span<byte> report) => false;
    }

    // SDL HIDAPI Windows 的持久 OVERLAPPED 读取。SdlHidTransport 串行化设备 I/O。
    internal sealed unsafe class WindowsHidTransport : IWindowsHidTransport, IWindowsHidFeatureTransport
    {
        private readonly SafeFileHandle file;
        private readonly EventWaitHandle completed = new(false, EventResetMode.AutoReset);
        private readonly EventWaitHandle readCompleted = new(false, EventResetMode.ManualReset);
        private NativeOverlapped* readOverlapped;
        private byte* readBuffer;
        private bool readPending;
        private bool disposed;
        private readonly int inputLength;
        private readonly int outputLength;
        private readonly int featureLength;
        private readonly bool writeAccess;
        public bool CanWrite => this.writeAccess && this.outputLength > 0;
        public bool CanWriteFeature => this.writeAccess;

        private WindowsHidTransport(SafeFileHandle file, int inputLength, int outputLength, int featureLength, bool writeAccess)
        {
            this.file = file;
            this.inputLength = inputLength;
            this.outputLength = outputLength;
            this.featureLength = featureLength;
            this.writeAccess = writeAccess;
            try
            {
                this.readOverlapped = (NativeOverlapped*)NativeMemory.AllocZeroed((nuint)sizeof(NativeOverlapped));
                this.readBuffer = (byte*)NativeMemory.Alloc((nuint)inputLength);
                this.readOverlapped->EventHandle = this.readCompleted.SafeWaitHandle.DangerousGetHandle();
            }
            catch
            {
                NativeMemory.Free(this.readBuffer);
                NativeMemory.Free(this.readOverlapped);
                this.completed.Dispose();
                this.readCompleted.Dispose();
                throw;
            }
        }

        internal static WindowsHidTransport Open(string path, bool readOnly = false, int minimumInputLength = 10)
        {
            SafeFileHandle file = Native.CreateFileW(path, readOnly ? 0x80000000u : 0xC0000000u, 3, 0, 3, 0x40000000, 0);
            bool transferred = false;
            nint preparsed = 0;
            try
            {
                if (file.IsInvalid)
                {
                    return null;
                }

                if (!Native.HidD_SetNumInputBuffers(file, 64))
                {
                    return null;
                }

                if (!Native.HidD_GetPreparsedData(file, out preparsed))
                {
                    return null;
                }

                HidCaps caps = default;
                int status = Native.HidP_GetCaps(preparsed, &caps);
                if (status < 0)
                {
                    return null;
                }

                if (caps.InputLength < minimumInputLength || caps.InputLength > 4096 || caps.OutputLength > 4096 || caps.FeatureLength > 4096)
                {
                    return null;
                }

                WindowsHidTransport transport = new(file, caps.InputLength, caps.OutputLength, caps.FeatureLength, !readOnly);
                transferred = true;
                return transport;
            }
            finally
            {
                if (preparsed != 0)
                {
                    Native.HidD_FreePreparsedData(preparsed);
                }

                if (!transferred)
                {
                    file.Dispose();
                }
            }
        }

        internal static ushort GetNameCrc(string path, string fallbackName)
        {
            using SafeFileHandle handle = Native.CreateFileW(path, 0, 3, 0, 3, 0, 0);
            if (handle.IsInvalid)
            {
                return SdlGamepadMapping.NameCrc(fallbackName);
            }

            char* manufacturer = stackalloc char[256];
            char* product = stackalloc char[256];
            new Span<char>(manufacturer, 256).Clear();
            new Span<char>(product, 256).Clear();
            bool hasProduct = Native.HidD_GetProductString(handle, product, 512);
            bool hasManufacturer = Native.HidD_GetManufacturerString(handle, manufacturer, 512);
            string productName = hasProduct ? new string(product) : fallbackName;
            string manufacturerName = hasManufacturer ? new string(manufacturer) : string.Empty;
            return SdlGamepadMapping.NameCrc(string.IsNullOrEmpty(manufacturerName) || string.IsNullOrEmpty(productName) ? productName : manufacturerName + " " + productName);
        }

        internal static string GetProductName(string path, string fallbackName)
        {
            using SafeFileHandle handle = Native.CreateFileW(path, 0, 3, 0, 3, 0, 0);
            if (handle.IsInvalid)
            {
                return fallbackName;
            }

            char* name = stackalloc char[256];
            new Span<char>(name, 256).Clear();
            return Native.HidD_GetProductString(handle, name, 512) ? new string(name) : fallbackName;
        }

        public int Read(Span<byte> report, int timeoutMilliseconds)
        {
            if (report.Length < this.inputLength)
            {
                throw new ArgumentException("HID input buffer is too small.", nameof(report));
            }

            if (this.disposed)
            {
                return -1;
            }

            if (!this.readPending)
            {
                this.readCompleted.Reset();
                *this.readOverlapped = default;
                this.readOverlapped->EventHandle = this.readCompleted.SafeWaitHandle.DangerousGetHandle();
                if (!Native.ReadFile(this.file, this.readBuffer, (uint)this.inputLength, out uint immediate, this.readOverlapped))
                {
                    if (Marshal.GetLastWin32Error() != 997)
                    {
                        return -1;
                    }

                    this.readPending = true;
                }
                else
                {
                    if (immediate > this.inputLength)
                    {
                        return -1;
                    }

                    new ReadOnlySpan<byte>(this.readBuffer, (int)immediate).CopyTo(report);
                    return NormalizeInputReport(report, (int)immediate);
                }
            }

            // timeout=0 只检查已有请求；没有数据时保留 buffer/OVERLAPPED，下一帧继续等待。
            if (!this.readCompleted.WaitOne(timeoutMilliseconds))
            {
                return 0;
            }

            this.readPending = false;
            if (!Native.GetOverlappedResult(this.file, this.readOverlapped, out uint transferred, false))
            {
                // XP 的 CancelIo 会同时取消这个线程的读请求；输出超时后允许重新发起读取。
                return Marshal.GetLastWin32Error() == 995 ? 0 : -1;
            }

            if (transferred > this.inputLength)
            {
                return -1;
            }

            new ReadOnlySpan<byte>(this.readBuffer, (int)transferred).CopyTo(report);
            return NormalizeInputReport(report, (int)transferred);
        }

        internal string ReadSerialNumber()
        {
            // SDL HIDAPI 对 USB 字符串使用不超过 126 个 UTF-16 字符，避免驱动长度限制。
            char* serial = stackalloc char[127];
            new Span<char>(serial, 127).Clear();
            return Native.HidD_GetSerialNumberString(this.file, serial, 252) ? new string(serial) : string.Empty;
        }

        internal static int NormalizeInputReport(Span<byte> report, int count)
        {
            // 对齐 SDL HIDAPI Windows：无编号报告的前导 0 是 Windows 添加的，不是按钮数据。
            if (count > 0 && report[0] == 0)
            {
                report.Slice(1, count - 1).CopyTo(report);
                return count - 1;
            }

            return count;
        }

        public bool Write(ReadOnlySpan<byte> report)
        {
            if (this.disposed || !CanWrite || report.Length == 0 || report.Length > 4096)
            {
                return false;
            }

            // SDL 在 Windows 8 之前用 SetOutputReport 发送描述符超过 512 字节的蓝牙报告。
            if (this.outputLength > 512 && !OperatingSystem.IsWindowsVersionAtLeast(6, 2))
            {
                fixed (byte* buffer = report)
                {
                    return Native.HidD_SetOutputReport(this.file, buffer, (uint)report.Length);
                }
            }

            // SDL HIDAPI 只补齐短报告，允许增强模式的报告超过描述符声明长度。
            int length = Math.Max(report.Length, this.outputLength);
            Span<byte> padded = stackalloc byte[length];
            padded.Clear();
            report.CopyTo(padded);
            fixed (byte* buffer = padded)
            {
                return Transfer(buffer, length, true, 1000) == length;
            }
        }

        public bool SetFeature(Span<byte> report)
        {
            if (this.disposed || !this.writeAccess || report.Length is < 1 or > 4096)
            {
                return false;
            }

            Span<byte> padded = stackalloc byte[Math.Max(report.Length, this.featureLength)];
            padded.Clear();
            report.CopyTo(padded);
            // SDL 使用同步 HidD_SetFeature，并按 caps.FeatureReportByteLength 补齐短报告。
            fixed (byte* buffer = padded)
            {
                return Native.HidD_SetFeature(this.file, buffer, (uint)padded.Length);
            }
        }

        public int GetFeature(Span<byte> report)
        {
            if (this.disposed || report.Length == 0)
            {
                return -1;
            }

            this.completed.Reset();
            NativeOverlapped overlapped = default;
            overlapped.EventHandle = this.completed.SafeWaitHandle.DangerousGetHandle();
            fixed (byte* buffer = report)
            {
                // HID_OUT_CTL_CODE(100)。HidD_GetFeature 不返回实际长度，无法验证 SDL 的 48 字节能力报告。
                bool success = Native.DeviceIoControl(this.file, 0x000B0192u, buffer, (uint)report.Length, buffer, (uint)report.Length, out uint transferred, &overlapped);
                if (!success && Marshal.GetLastWin32Error() != 997)
                {
                    return -1;
                }

                // 与 SDL 一样等待驱动完成，不再人为以 200 ms 取消 Feature 请求。
                if (!Native.GetOverlappedResult(this.file, &overlapped, out transferred, true))
                {
                    return -1;
                }

                if (buffer[0] == 0)
                {
                    transferred++;
                }

                return transferred <= report.Length ? (int)transferred : -1;
            }
        }

        private int Transfer(byte* buffer, int length, bool write, int timeout)
        {
            this.completed.Reset();
            NativeOverlapped overlapped = default;
            overlapped.EventHandle = this.completed.SafeWaitHandle.DangerousGetHandle();
            uint transferred;
            bool success = write ? Native.WriteFile(this.file, buffer, (uint)length, out transferred, &overlapped) : Native.ReadFile(this.file, buffer, (uint)length, out transferred, &overlapped);
            if (success)
            {
                return (int)transferred;
            }

            if (Marshal.GetLastWin32Error() != 997) // ERROR_IO_PENDING
            {
                return -1;
            }

            if (this.completed.WaitOne(timeout))
            {
                return Native.GetOverlappedResult(this.file, &overlapped, out transferred, false) ? (int)transferred : -1;
            }

            // CancelIo 在 XP 上也可用；必须等待取消完成后才能释放固定缓冲区和 OVERLAPPED。
            Native.CancelIo(this.file);
            if (Native.GetOverlappedResult(this.file, &overlapped, out transferred, true))
            {
                return (int)transferred;
            }

            return Marshal.GetLastWin32Error() == 995 ? 0 : -1; // ERROR_OPERATION_ABORTED
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            if (this.readPending)
            {
                Native.CancelIo(this.file);
                _ = Native.GetOverlappedResult(this.file, this.readOverlapped, out _, true);
                this.readPending = false;
            }

            this.file.Dispose();
            NativeMemory.Free(this.readBuffer);
            this.readBuffer = null;
            NativeMemory.Free(this.readOverlapped);
            this.readOverlapped = null;
            this.readCompleted.Dispose();
            this.completed.Dispose();
        }

        [StructLayout(LayoutKind.Explicit, Size = 64)]
        private struct HidCaps
        {
            [FieldOffset(4)]
            internal ushort InputLength;
            [FieldOffset(6)]
            internal ushort OutputLength;
            [FieldOffset(8)]
            internal ushort FeatureLength;
        }

        private static class Native
        {
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("hid.dll", ExactSpelling = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_SetFeature(SafeFileHandle file, byte* data, uint length);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("hid.dll", ExactSpelling = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_SetOutputReport(SafeFileHandle file, byte* data, uint length);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("hid.dll", ExactSpelling = true, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_SetNumInputBuffers(SafeFileHandle file, uint count);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("hid.dll", ExactSpelling = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_GetSerialNumberString(SafeFileHandle file, char* text, uint size);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern bool DeviceIoControl(SafeFileHandle file, uint code, byte* input, uint inputSize, byte* output, uint outputSize, out uint transferred, NativeOverlapped* overlapped);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("hid.dll", ExactSpelling = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_GetProductString(SafeFileHandle file, char* text, uint size);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("hid.dll", ExactSpelling = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_GetManufacturerString(SafeFileHandle file, char* text, uint size);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
            internal static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern bool ReadFile(SafeFileHandle file, byte* data, uint length, out uint read, NativeOverlapped* overlapped);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern bool WriteFile(SafeFileHandle file, byte* data, uint length, out uint written, NativeOverlapped* overlapped);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern bool GetOverlappedResult(SafeFileHandle file, NativeOverlapped* overlapped, out uint transferred, bool wait);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern bool CancelIo(SafeFileHandle file);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("hid.dll", ExactSpelling = true, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_GetPreparsedData(SafeFileHandle file, out nint data);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("hid.dll", ExactSpelling = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_FreePreparsedData(nint data);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("hid.dll", ExactSpelling = true)]
            internal static extern int HidP_GetCaps(nint preparsed, HidCaps* caps);
        }
    }
}
