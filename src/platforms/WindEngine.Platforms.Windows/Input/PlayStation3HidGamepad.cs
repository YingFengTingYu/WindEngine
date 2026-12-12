using WindEngine.Platforms.Windows.Input.Sdl;
using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input
{
    using System;
    using WindEngine;

    // SDL PS3/PS3ThirdParty/SonySixaxis 输入。Sixaxis 驱动通过 Feature 0 轮询状态。
    internal sealed class PlayStation3HidGamepad(IWindowsHidTransport transport, bool thirdParty, bool bluetooth, bool shanwan = false, bool analogButtons = true) : WindowsHidGamepad(transport), IWindowsHidRumble
    {
        private bool rumbleTouched;
        public bool SupportsRumble => !thirdParty && this.Transport.CanWrite;

        private bool sixaxis;
        private bool interruptInput;
        private bool featureRead;
        protected override void BeginUpdate() => this.featureRead = false;
        internal override string Name => this.sixaxis ? "Sony Sixaxis HID" : "PlayStation 3 HID";
        protected override bool ReportsOnlyChanges => true;

        internal static bool DetectThirdParty(IWindowsHidTransport transport)
        {
            if (transport is not IWindowsHidFeatureTransport feature)
            {
                return false;
            }

            Span<byte> data = stackalloc byte[64];
            data.Clear();
            data[0] = 3;
            if (feature.GetFeature(data) == 8 && data[2] == 0x26)
            {
                return true;
            }

            data.Clear();
            return feature.GetFeature(data) == 9 && data[2] == 0x26;
        }

        protected override bool PrepareDevice()
        {
            if (thirdParty)
            {
                return true;
            }

            if (this.Transport is not IWindowsHidFeatureTransport feature)
            {
                return false;
            }

            if (bluetooth)
            {
                Span<byte> report = stackalloc byte[]
                {
                    0xF4,
                    0x42,
                    3,
                    0,
                    0
                };
                _ = feature.SetFeature(report);
                return true;
            }

            Span<byte> data = stackalloc byte[64];
            data.Clear();
            data[0] = 0xF2;
            int count = feature.GetFeature(data[..17]);
            if (count < 0)
            {
                data.Clear();
                count = feature.GetFeature(data);
                if (count < 21 || data[0] != 0)
                {
                    return false;
                }

                this.sixaxis = true;
                return true;
            }

            data.Clear();
            data[0] = 0xF5;
            if (feature.GetFeature(data[..8]) < 0)
            {
                data.Clear();
                count = feature.GetFeature(data);
                this.sixaxis = count >= 21 && data[0] == 0;
                return this.sixaxis;
            }

            // 初始化输出不得发送给 ShanWan，否则会触发持续震动。
            if (!shanwan && this.Transport.CanWrite)
            {
                _ = this.Transport.Write(data[..1]);
            }

            return true;
        }

        protected override int ReadInput(Span<byte> data, int timeout)
        {
            if (!this.sixaxis)
            {
                int count = this.Transport.Read(data, timeout);
                if (count > 0)
                {
                    this.interruptInput = true;
                    return count;
                }

                if (thirdParty || bluetooth || this.interruptInput || this.Transport is not IWindowsHidFeatureTransport probe)
                {
                    return count;
                }

                Span<byte> report = stackalloc byte[64];
                report.Clear();
                int length = probe.GetFeature(report);
                if (length < 21 || length > 64 || report[0] != 0)
                {
                    return count;
                }

                this.sixaxis = true;
                report[..length].CopyTo(data);
                return length;
            }

            if (this.featureRead)
            {
                return 0;
            } // 每次刷新只读取一次 Feature，不在 drain 循环中重复请求。

            this.featureRead = true;
            data[..64].Clear();
            return ((IWindowsHidFeatureTransport)this.Transport).GetFeature(data[..64]);
        }

        internal override bool TryDecode(ReadOnlySpan<byte> d, int id, out InputGamePadState state)
        {
            state = default;
            if (this.sixaxis)
            {
                if (d.Length < 21 || d[0] != 0)
                {
                    return false;
                }

                d = d[1..];
            }

            if (thirdParty)
            {
                if (d.Length < 18)
                {
                    return false;
                }

                bool old = d.Length == 18;
                InputGamePadButtons buttons = SdlHidInput.Face((byte)((d[0] & 0x38) | ((d[0] & 1) << 2) | ((d[0] & 6) >> 1)));
                if ((d[1] & 1) != 0)
                {
                    buttons |= InputGamePadButtons.Back;
                }

                if ((d[1] & 2) != 0)
                {
                    buttons |= InputGamePadButtons.Start;
                }

                if (!old && analogButtons)
                {
                    if (d[7] != 0)
                    {
                        buttons |= InputGamePadButtons.DPadUp;
                    }

                    if (d[8] != 0)
                    {
                        buttons |= InputGamePadButtons.DPadRight;
                    }

                    if (d[9] != 0)
                    {
                        buttons |= InputGamePadButtons.DPadDown;
                    }

                    if (d[10] != 0)
                    {
                        buttons |= InputGamePadButtons.DPadLeft;
                    }
                }
                else
                {
                    buttons |= SdlHidInput.Hat(old ? d[1] >> 4 : d[2] & 15);
                }

                int offset = old ? 2 : 3;
                state = new(id, buttons, Stick(d, offset), !old && (d[0] & 64) != 0 ? 1 : d[old ? 16 : 17] / 255f, !old && (d[0] & 128) != 0 ? 1 : d[old ? 17 : 18] / 255f, Stick(d, offset + 2));
                return true;
            }

            if (d.Length == 7)
            {
                byte miniFace = (byte)((d[4] & 15) | ((d[4] & 16) << 3) | ((d[4] & 32) << 1) | ((d[4] & 64) >> 1) | ((d[4] & 128) >> 3));
                state = SdlHidInput.SonyState(id, d, miniFace, d[5], (byte)((d[5] & 4) != 0 ? 255 : 0), (byte)((d[5] & 8) != 0 ? 255 : 0));
                return true;
            }

            if (d.Length < 20 || (!this.sixaxis && (d[0] != 1 || d[1] == 255)))
            {
                return false;
            }

            InputGamePadButtons b = 0;
            byte controls = d[2];
            byte face = d[3];
            if ((controls & 2) != 0) b |= InputGamePadButtons.LeftStick;
            if ((controls & 4) != 0) b |= InputGamePadButtons.RightStick;
            if ((controls & 1) != 0)
            {
                b |= InputGamePadButtons.Back;
            }

            if ((controls & 8) != 0)
            {
                b |= InputGamePadButtons.Start;
            }

            if ((controls & 16) != 0)
            {
                b |= InputGamePadButtons.DPadUp;
            }

            if ((controls & 32) != 0)
            {
                b |= InputGamePadButtons.DPadRight;
            }

            if ((controls & 64) != 0)
            {
                b |= InputGamePadButtons.DPadDown;
            }

            if ((controls & 128) != 0)
            {
                b |= InputGamePadButtons.DPadLeft;
            }

            if ((face & 4) != 0)
            {
                b |= InputGamePadButtons.LeftShoulder;
            }

            if ((face & 8) != 0)
            {
                b |= InputGamePadButtons.RightShoulder;
            }

            if ((face & 16) != 0)
            {
                b |= InputGamePadButtons.Y;
            }

            if ((face & 32) != 0)
            {
                b |= InputGamePadButtons.B;
            }

            if ((face & 64) != 0)
            {
                b |= InputGamePadButtons.A;
            }

            if ((face & 128) != 0)
            {
                b |= InputGamePadButtons.X;
            }

            state = new(id, b, Stick(d, 6), d[18] / 255f, d[19] / 255f, Stick(d, 8));
            return true;
        }

        private static InputPoint Stick(ReadOnlySpan<byte> d, int offset) => new(Axis(d[offset]), -Axis(d[offset + 1]));
        private static float Axis(byte value) => (value * 257 - 32768) / (value < 128 ? 32768f : 32767f);
        public bool SetRumble(ushort lowFrequency, ushort highFrequency)
        {
            if (!SupportsRumble)
            {
                return false;
            }

            if (!this.rumbleTouched && lowFrequency == 0 && highFrequency == 0)
            {
                return true;
            }

            this.rumbleTouched = true;
            bool success = this.Transport.WriteOutput(CreateRumbleReport(this.sixaxis, lowFrequency, highFrequency));
            if (success && lowFrequency == 0 && highFrequency == 0)
            {
                this.rumbleTouched = false;
            }

            return success;
        }

        internal static byte[] CreateRumbleReport(bool sixaxis, ushort lowFrequency, ushort highFrequency)
        {
            byte[] report = new byte[49];
            if (sixaxis)
            {
                // SDL Sony sixaxis.sys 的命令 2；报告本身以 0 开头，没有额外偏移。
                report[1] = 2;
                report[5] = 0xFF;
                report[7] = 0xFF;
                report[6] = (byte)((highFrequency >> 8) != 0 ? 1 : 0);
                report[8] = (byte)(lowFrequency >> 8);
            }
            else
            {
                ReadOnlySpan<byte> effects = [1, 255, 0, 255, 0, 0, 0, 0, 0, 0, 255, 0x27, 0x10, 0, 0x32, 255, 0x27, 0x10, 0, 0x32, 255, 0x27, 0x10, 0, 0x32, 255, 0x27, 0x10, 0, 0x32, 0, 0, 0, 0, 0];
                report[0] = 1;
                effects.CopyTo(report.AsSpan(1));
                report[3] = (byte)((highFrequency >> 8) != 0 ? 1 : 0);
                report[5] = (byte)(lowFrequency >> 8);
                report[10] = 1; // 未分配 SDL player index（-1）对应的默认 LED 位。
            }

            return report;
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
            finally
            {
                base.Dispose();
            }
        }
    }
}
