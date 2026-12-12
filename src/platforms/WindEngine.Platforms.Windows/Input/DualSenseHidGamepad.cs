using WindEngine.Platforms.Windows.Input.Sdl;
using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input
{
    using WindEngine;
    using System;
    using System.Buffers.Binary;

    // SDL release-3.4.16: SDL_hidapi_ps5.c 的简单/通用报告解析与蓝牙校验。
    // 第三方须经 SDL 分类/能力报告识别；接收器以包序号变化确认手柄在线。
    internal sealed class DualSenseHidGamepad : WindowsHidGamepad, IWindowsHidRumble
    {
        private string reportKind = "HID";
        private readonly SdlSonyDeviceProfile profile;
        private uint lastSequence;
        private bool simpleReports;
        private bool enhancedBluetooth;
        private long nextTickle;
        private bool rumbleTouched;
        private bool improvedRumble; // SDL 仅原装 Sony 使用新版仿真；第三方使用兼容模式。
        private bool firmwareChecked;
        public bool SupportsRumble => this.profile.VibrationSupported && this.Transport.CanWrite;
        internal override string Name => (this.profile.OriginalSony ? "DualSense " : "PS5-compatible ") + this.reportKind;
        protected override bool ReportsOnlyChanges => !this.profile.Receiver && !this.simpleReports;
        protected override bool KeepTransportWhileIdle => true;

        internal DualSenseHidGamepad(IWindowsHidTransport transport, SdlSonyDeviceProfile profile = null) : base(transport)
        {
            this.profile = profile ?? SdlSonyDeviceProfile.SonyPs5;
            this.improvedRumble = this.profile.OriginalSony;
        }

        protected override bool PrepareDevice()
        {
            if (SonyConnection?.Bus == WindowsHidBus.Usb)
            {
                ReadFirmware();
            }

            return true;
        }

        private void ReadFirmware()
        {
            if (this.firmwareChecked)
            {
                return;
            }

            this.firmwareChecked = true;
            if (this.profile.OriginalSony && this.Transport is IWindowsHidFeatureTransport feature)
            {
                Span<byte> data = stackalloc byte[64];
                data.Clear();
                data[0] = 0x20;
                int count = feature.GetFeature(data);
                ushort firmware = count >= 46 && count <= data.Length && data[0] == 0x20 ? BinaryPrimitives.ReadUInt16LittleEndian(data[44..]) : (ushort)0;
                this.improvedRumble = this.profile.IsDualSenseEdge || firmware == 0 || firmware >= 0x0224;
            }
        }

        internal override bool TryDecode(ReadOnlySpan<byte> report, int id, out InputGamePadState state)
        {
            state = default;
            if (report.Length == 0)
            {
                return false;
            }

            if (report[0] == 0x01)
            {
                if (!this.profile.Receiver && report.Length is 10 or 78)
                {
                    ReadOnlySpan<byte> packet = report[1..];
                    state = SdlHidInput.SonyState(id, packet, packet[4], packet[5], packet[7], packet[8]);
                    this.reportKind = "simple report";
                    this.simpleReports = true;
                    // SDL 对初始简单蓝牙报告不查询 Feature，避免意外切换增强模式。
                    this.firmwareChecked = true;
                    return true;
                }

                if (report.Length < (this.profile.AlternateReport ? 48 : 64))
                {
                    return false;
                }

                ReadOnlySpan<byte> full = report[1..];
                if (this.profile.Receiver)
                {
                    uint sequence = BinaryPrimitives.ReadUInt32LittleEndian(full.Slice(11, 4));
                    if (sequence == this.lastSequence)
                    {
                        return false;
                    }

                    bool initialized = this.lastSequence != 0;
                    this.lastSequence = sequence;
                    if (!initialized)
                    {
                        return false;
                    }
                }

                state = SdlHidInput.SonyState(id, full, full[7], full[8], full[4], full[5]);
                this.reportKind = "USB full report";
                this.simpleReports = false;
                return true;
            }

            if (report[0] == 0x31 && report.Length == 78 && SdlHidInput.VerifyInputCrc(report))
            {
                ReadOnlySpan<byte> full = report[2..];
                state = SdlHidInput.SonyState(id, full, full[7], full[8], full[4], full[5]);
                this.reportKind = "Bluetooth full report";
                this.simpleReports = false;
                this.enhancedBluetooth = true;
                ReadFirmware();
                return true;
            }

            return false;
        }

        protected override bool UpdateTransport()
        {
            if (this.simpleReports || !this.enhancedBluetooth || !this.Transport.CanWrite || InputAge < 500 || Environment.TickCount64 < this.nextTickle)
            {
                return true;
            }

            this.nextTickle = Environment.TickCount64 + 500;
            Span<byte> packet = stackalloc byte[78];
            packet.Clear();
            packet[0] = 0x31;
            packet[1] = 2;
            _ = this.Transport.WriteOutput(packet, SdlHidOutputMerge.Never); // SDL 无 CRC 保活空包；输出失败不直接销毁输入接口。
            return true;
        }

        public bool SetRumble(ushort lowFrequency, ushort highFrequency)
        {
            if (!SupportsRumble)
            {
                return false;
            }

            bool enabled = lowFrequency != 0 || highFrequency != 0;
            if (!this.rumbleTouched && !enabled)
            {
                return true;
            }

            bool bluetooth = SonyConnection?.Bus == WindowsHidBus.Bluetooth;
            if (!this.rumbleTouched)
            {
                this.rumbleTouched = true;
                // SDL RumbleStart：先停止音频触觉；明确请求震动时才允许简单蓝牙进入增强报告。
                if (!this.Transport.WriteOutput(CreateRumbleReport(bluetooth, this.improvedRumble, 0, 0, true), SdlHidOutputMerge.DualSense))
                {
                    return false;
                }

                if (bluetooth && this.simpleReports)
                {
                    System.Threading.Thread.Sleep(10);
                }
            }

            bool success = this.Transport.WriteOutput(CreateRumbleReport(bluetooth, this.improvedRumble, lowFrequency, highFrequency), SdlHidOutputMerge.DualSense);
            if (success && !enabled)
            {
                this.rumbleTouched = false;
            }

            return success;
        }

        internal static byte[] CreateRumbleReport(bool bluetooth, bool improved, ushort lowFrequency, ushort highFrequency, bool start = false)
        {
            byte[] packet = new byte[bluetooth ? 78 : 48];
            packet[0] = bluetooth ? (byte)0x31 : (byte)0x02;
            if (bluetooth)
            {
                packet[2] = 0x10;
            }

            int offset = bluetooth ? 3 : 1;
            if (lowFrequency != 0 || highFrequency != 0)
            {
                packet[offset] = improved ? (byte)2 : (byte)3;
                if (improved)
                {
                    packet[offset + 38] = 4;
                }

                packet[offset + 2] = (byte)(highFrequency >> (improved ? 8 : 9));
                packet[offset + 3] = (byte)(lowFrequency >> (improved ? 8 : 9));
            }

            if (start)
            {
                packet[offset] |= 2;
            }

            // 全零有效位的停止包同时恢复音频触觉，不设置自适应扳机、灯光或音量字段。
            if (bluetooth)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(74), SdlHidInput.Crc32(0xA2, packet.AsSpan(0, 74)));
            }

            return packet;
        }

        public override void Dispose()
        {
            try
            {
                this.Transport.FlushOutput();
                if (this.rumbleTouched)
                {
                    _ = SetRumble(0, 0);
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                base.Dispose();
            }
        }
    }
}
