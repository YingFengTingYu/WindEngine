using WindEngine.Platforms.Windows.Input.Sdl;
using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input
{
    using System;
    using System.Buffers.Binary;
    using WindEngine;

    // SDL Steam Controller、Steam Deck、Triton 的输入和 lizard 模式生命周期。
    internal sealed class SteamHidGamepad(IWindowsHidTransport transport, SdlControllerType family, bool bluetooth, bool receiver = false, Action<int> retryDelay = null) : WindowsHidGamepad(transport), IWindowsHidRumble
    {
        private SdlWindowsDelay timer;
        private void DelayRetry()
        {
            if (retryDelay != null)
            {
                retryDelay(500);
            }
            else
            {
                (this.timer ??= new SdlWindowsDelay()).DelayMicroseconds(500);
            }
        }

        private readonly byte[] assembled = new byte[144];
        private int expectedSegment;
        private long nextWatchdog;
        private int deckWatchdog;
        private bool settingsTouched;
        private uint buttons;
        private InputPoint scLeft, scRight;
        private float scLt, scRt;
        private bool configured;
        private bool connected;
        private bool rumbling;
        private bool Deck => family == SdlControllerType.SteamControllerNeptune;
        private bool Triton => family == SdlControllerType.SteamControllerTriton;
        internal override string Name => family + " HID";
        public bool SupportsRumble => Triton ? this.Transport.CanWrite : Deck && this.Transport is IWindowsHidFeatureTransport { CanWriteFeature: true };
        public int RumbleRefreshMilliseconds => Triton ? 40 : 0;

        public bool SetRumble(ushort lowFrequency, ushort highFrequency)
        {
            if (!SupportsRumble)
            {
                return false;
            }

            this.rumbling = lowFrequency != 0 || highFrequency != 0;
            if (Triton)
            {
                Span<byte> output = stackalloc byte[10];
                output.Clear();
                output[0] = 0x80;
                BinaryPrimitives.WriteUInt16LittleEndian(output[4..], lowFrequency);
                BinaryPrimitives.WriteUInt16LittleEndian(output[7..], highFrequency);
                return this.Transport.WriteOutput(output);
            }

            Span<byte> payload = stackalloc byte[9];
            payload.Clear();
            BinaryPrimitives.WriteUInt16LittleEndian(payload[3..], lowFrequency);
            BinaryPrimitives.WriteUInt16LittleEndian(payload[5..], highFrequency);
            payload[7] = 2;
            // SDL Steam Deck 的 EB 命令头 length 保持零；原 Steam Controller 没有此 rumble 实现。
            return Send(0xEB, payload, includeLength: false);
        }

        internal override string ConnectionFamily => family.ToString();
        protected override bool ReportsOnlyChanges => true;
        internal override bool IsReceiver => receiver;
        internal override string ProtocolSerial => string.Empty; // SDL 丢弃 Windows 提供的不可靠 Steam 序列号。

        internal static bool Supports(WindowsHidDescriptor descriptor)
        {
            SdlControllerType type = SdlControllerDatabase.Classify(descriptor.Vendor, descriptor.Product);
            if (type is not (SdlControllerType.SteamController or SdlControllerType.SteamControllerV2 or SdlControllerType.SteamControllerNeptune or SdlControllerType.SteamControllerTriton))
            {
                return false;
            }

            if (descriptor.UsagePage == 1 && descriptor.Usage is 2 or 6)
            {
                return false;
            }

            int number = InterfaceNumber(descriptor.Path);
            if (descriptor.Product == 0x1142)
            {
                return number is >= 1 and <= 4;
            }

            if (descriptor.Product is 0x1304 or 0x1305)
            {
                return number is >= 2 and <= 5;
            }

            return number == 2 || number < 0 || type is SdlControllerType.SteamControllerNeptune or SdlControllerType.SteamControllerTriton;
        }

        private static int InterfaceNumber(string path)
        {
            int marker = path.IndexOf("&mi_", StringComparison.OrdinalIgnoreCase);
            return marker >= 0 && marker + 6 <= path.Length && byte.TryParse(path.AsSpan(marker + 4, 2), System.Globalization.NumberStyles.HexNumber, null, out byte value) ? value : -1;
        }

        protected override bool PrepareDevice()
        {
            if (this.Transport is not IWindowsHidFeatureTransport)
            {
                return false;
            }

            if (Triton)
            {
                return true;
            } // 接收器空槽不写设置，取得实际连接后才关闭 lizard 模式。

            if (receiver && !Triton)
            {
                return Send(0xB4, []);
            } // 请求无线状态，空槽保留接口等待连接包。

            if (Deck)
            {
                // SDL 用一次 16 ms 读取确认 Deck 控制器端点，不能接管同 VID/PID 的键鼠端点。
                Span<byte> endpoint = stackalloc byte[4096];
                if (this.Transport.Read(endpoint, 16) <= 0)
                {
                    return false;
                }
            }

            this.configured = Configure();
            return this.configured;
        }

        private bool Configure()
        {
            if (Triton)
            {
                this.nextWatchdog = Environment.TickCount64 + 3000;
                _ = Send(0x87, [9, 0, 0]);
                return true; // 上游不以 lizard 设置成功作为 Triton 输入连接条件。
            }

            if (!Deck && (!Send(0x83, []) || !ReadAttributes()))
            {
                return false;
            }

            if (!Send(0x81, []))
            {
                return false;
            }

            this.settingsTouched = true;
            if (Deck)
            {
                if (!Send(0x87, [24, 0, 0, 7, 7, 0, 8, 7, 0, 52, 255, 255, 53, 255, 255]))
                {
                    return false;
                }

                DiscardFeatureReply();
                return true;
            }

            return Send(0x8E, []) && Send(0x87, [49, 2, 0, 7, 7, 0, 8, 7, 0, 24, 0, 0]);
        }

        private void DiscardFeatureReply()
        {
            Span<byte> data = stackalloc byte[65];
            data.Clear();
            _ = ((IWindowsHidFeatureTransport)this.Transport).GetFeature(data);
        }

        private bool ReadAttributes()
        {
            Span<byte> data = stackalloc byte[65];
            for (int attempt = 0; attempt < 10; attempt++)
            {
                data.Clear();
                int count = ReadFeature(data);
                if (count >= 3 && data[1] == 0x83)
                {
                    return data[2] <= count;
                }
            }

            return false;
        }

        private int ReadFeature(Span<byte> data)
        {
            IWindowsHidFeatureTransport feature = (IWindowsHidFeatureTransport)this.Transport;
            if (!bluetooth)
            {
                for (int attempt = 0; attempt < 50; attempt++)
                {
                    int count = feature.GetFeature(data);
                    if (count >= 0)
                    {
                        return count;
                    }

                    DelayRetry();
                }

                return -1;
            }

            Span<byte> segment = stackalloc byte[21];
            int expected = 0, emptyReads = 0;
            // Windows BLE Feature 返回两个 report ID；SDL 仅接受拼接后小于 65 字节的回复。
            while (emptyReads < 8)
            {
                segment.Clear();
                segment[0] = 3;
                int count = feature.GetFeature(segment);
                if (count != 21 || segment[1] != 3 || (segment[2] & 0x80) == 0)
                {
                    emptyReads++;
                    continue;
                }

                emptyReads = 0;
                int index = segment[2] & 7;
                if (index != expected)
                {
                    expected = 0;
                    if (index != 0)
                    {
                        continue;
                    }
                }

                if (index >= 3)
                {
                    return -1;
                }

                const int size = 18;
                segment.Slice(3, size).CopyTo(data[(1 + index * 18)..]);
                if ((segment[2] & 0x40) != 0)
                {
                    return 1 + index * 18 + size;
                }

                expected = index + 1;
            }

            return -1;
        }

        private bool Send(byte command, ReadOnlySpan<byte> payload, bool includeLength = true)
        {
            IWindowsHidFeatureTransport feature = (IWindowsHidFeatureTransport)this.Transport;
            Span<byte> data = stackalloc byte[65];
            data.Clear();
            data[0] = Triton ? (byte)1 : (byte)0;
            data[1] = command;
            data[2] = includeLength ? (byte)payload.Length : (byte)0;
            payload.CopyTo(data[3..]);
            if (bluetooth && !Triton)
            {
                int total = payload.Length + 2;
                Span<byte> segment = stackalloc byte[20];
                for (int offset = 0; offset < total; offset += 18)
                {
                    segment.Clear();
                    segment[0] = 3;
                    int count = Math.Min(18, total - offset);
                    segment[1] = (byte)(0x80 | (offset / 18) | (offset + count == total ? 0x40 : 0));
                    data.Slice(1 + offset, count).CopyTo(segment[2..]);
                    if (!feature.SetFeature(segment))
                    {
                        return false;
                    }
                }

                return true;
            }

            int attempts = Deck || Triton ? 1 : 50;
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                if (feature.SetFeature(data[..(Triton ? 64 : 65)]))
                {
                    return true;
                }

                if (!Deck && !Triton)
                {
                    DelayRetry();
                }
            }

            return false;
        }

        protected override bool UpdateTransport()
        {
            if ((receiver || Triton) && !this.connected)
            {
                return true;
            }

            if (Triton)
            {
                if (Environment.TickCount64 >= this.nextWatchdog)
                {
                    _ = Configure();
                }

                return true;
            }

            if (!Deck || this.deckWatchdog++ <= 200)
            {
                return true;
            }

            this.deckWatchdog = 0;
            if (!Send(0x81, []) || !Send(0x87, [8, 7, 0]))
            {
                return false;
            }

            DiscardFeatureReply();
            return true;
        }

        public override void Dispose()
        {
            try
            {
                this.Transport.FlushOutput();
                if (this.rumbling)
                {
                    _ = SetRumble(0, 0);
                }

                if (this.settingsTouched)
                {
                    this.configured = false;
                    this.settingsTouched = false;
                    // Deck/Triton 由 watchdog 恢复；原 Steam Controller 还需恢复右触摸板鼠标模式。
                    if (!Triton && !Deck)
                    {
                        _ = Send(0x85, []);
                        _ = Send(0x8E, []);
                        _ = Send(0x87, [8, 0, 0]);
                    }
                }
            }
            finally
            {
                try
                {
                    base.Dispose();
                }
                finally
                {
                    this.timer?.Dispose();
                }
            }
        }

        internal override bool TryDecode(ReadOnlySpan<byte> d, int id, out InputGamePadState state)
        {
            state = default;
            if (bluetooth && !Triton && d.Length == 20 && d[0] == 3)
            {
                int segment = d[1] & 7;
                if ((d[1] & 128) == 0)
                {
                    return false;
                }

                if (segment != this.expectedSegment)
                {
                    this.expectedSegment = 0;
                    if (segment != 0)
                    {
                        return false;
                    }
                }

                d[2..].CopyTo(this.assembled.AsSpan(segment * 18));
                if ((d[1] & 64) == 0)
                {
                    this.expectedSegment = segment + 1;
                    return false;
                }

                this.expectedSegment = 0;
                d = this.assembled.AsSpan(0, (segment + 1) * 18);
            }

            InputPoint left, right;
            float lt, rt;
            uint mask;
            if (Triton)
            {
                if (d.Length >= 2 && d[0] is 0x46 or 0x79)
                {
                    if (d[1] == 1)
                    {
                        this.connected = false;
                        this.configured = false;
                        LayoutRevision++;
                        return true;
                    }

                    if (d[1] == 2)
                    {
                        this.configured = Configure();
                    }

                    return false;
                }

                if (d.Length < 18 || d[0] is not (0x42 or 0x45 or 0x47))
                {
                    return false;
                }

                mask = BinaryPrimitives.ReadUInt32LittleEndian(d[2..]);
                left = Stick(d, 10);
                right = Stick(d, 14);
                lt = Math.Clamp(BinaryPrimitives.ReadInt16LittleEndian(d[6..]) / 32767f, 0, 1);
                rt = Math.Clamp(BinaryPrimitives.ReadInt16LittleEndian(d[8..]) / 32767f, 0, 1);
            }
            else if (Deck)
            {
                if (d.Length != 64 || d[0] != 1 || d[1] != 0 || d[2] != 9 || d[3] != 64)
                {
                    return false;
                }

                mask = BinaryPrimitives.ReadUInt32LittleEndian(d[8..]);
                lt = Math.Clamp(SdlHidInput.U16(d, 44) / 32767f, 0, 1);
                rt = Math.Clamp(SdlHidInput.U16(d, 46) / 32767f, 0, 1);
                left = Stick(d, 48);
                right = Stick(d, 52);
            }
            else
            {
                if (d.Length >= 5 && d[0] == 1 && d[1] == 0 && d[2] == 3)
                {
                    if (d[4] == 1)
                    {
                        this.connected = false;
                        this.configured = false;
                        LayoutRevision++;
                        return true;
                    }

                    if (d[4] == 2)
                    {
                        this.configured = Configure();
                    }

                    return false;
                }

                if (d.Length >= 2 && (d[0] & 15) == 4)
                {
                    if (!DecodeBle(d))
                    {
                        return false;
                    }
                }
                else
                {
                    if (d.Length < 24 || d[0] != 1 || d[1] != 0 || d[2] is not (1 or 7))
                    {
                        return false;
                    }

                    this.buttons = BinaryPrimitives.ReadUInt32LittleEndian(d[8..]) & 0xFFFFFF;
                    if ((this.buttons & 0x80000) == 0)
                    {
                        this.scLeft = Stick(d, 16);
                    }
                    else if ((this.buttons & 0x800000) == 0)
                    {
                        this.scLeft = default;
                    }

                    this.scRight = RotateRight(d[20..]);
                    this.scLt = Trigger(d[11]);
                    this.scRt = Trigger(d[12]);
                }

                mask = this.buttons;
                left = this.scLeft;
                right = this.scRight;
                lt = this.scLt;
                rt = this.scRt;
            }

            if (!this.connected)
            {
                if (!this.configured)
                {
                    this.configured = Configure();
                }

                if (!this.configured)
                {
                    return false;
                }

                this.connected = true;
                LayoutRevision++;
            }

            state = new(id, MapButtons(mask, Triton), left, lt, rt, right);
            return true;
        }

        private bool DecodeBle(ReadOnlySpan<byte> d)
        {
            int flags = (d[0] & 0xF0) | (d[1] << 8);
            int required = 2;
            ReadOnlySpan<int> sizes = [3, 2, 3, 4, 4, 4, 6, 6, 8];
            for (int i = 0; i < sizes.Length; i++)
            {
                if ((flags & (16 << i)) != 0)
                {
                    required += sizes[i];
                }
            }

            if (d.Length < required)
            {
                return false;
            }

            int offset = 2;
            if ((flags & 16) != 0)
            {
                this.buttons = (uint)(d[offset] | d[offset + 1] << 8 | d[offset + 2] << 16);
                offset += 3;
            }

            if ((flags & 32) != 0)
            {
                this.scLt = Trigger(d[offset]);
                this.scRt = Trigger(d[offset + 1]);
                offset += 2;
            }

            if ((flags & 64) != 0)
            {
                offset += 3;
            }

            if ((flags & 128) != 0)
            {
                this.scLeft = Stick(d, offset);
                offset += 4;
            }

            if ((flags & 256) != 0)
            {
                offset += 4;
            }

            if ((flags & 512) != 0)
            {
                this.scRight = RotateRight(d[offset..]);
            }

            return true;
        }

        private InputPoint RotateRight(ReadOnlySpan<byte> d)
        {
            int x = BinaryPrimitives.ReadInt16LittleEndian(d), y = BinaryPrimitives.ReadInt16LittleEndian(d[2..]);
            int rotatedX = Math.Clamp((int)(x * 0.9659258f - y * 0.258819f) + ((this.buttons & 0x100000) != 0 ? 1000 : 0), -32768, 32767);
            int rotatedY = Math.Clamp((int)(x * 0.258819f + y * 0.9659258f) + ((this.buttons & 0x100000) != 0 ? 1000 : 0), -32768, 32767);
            return new(Normalize(rotatedX), Normalize(rotatedY));
        }

        private static InputPoint Stick(ReadOnlySpan<byte> d, int offset) => new(SdlHidInput.Signed16(d, offset), SdlHidInput.Signed16(d, offset + 2));
        private static float Normalize(int v) => v < 0 ? v / 32768f : v / 32767f;
        private static float Trigger(byte value) => Math.Clamp(((value << 7) | value) / 26000f, 0, 1);
        private static InputGamePadButtons MapButtons(uint mask, bool triton)
        {
            ReadOnlySpan<uint> flags = triton ? [1u, 2, 4, 8, 0x80000, 0x200, 0x4000, 0x40, 0x2000, 0x400, 0x1000, 0x800] : [0x80u, 0x20, 0x40, 0x10, 8, 4, 0x1000, 0x4000, 0x100, 0x800, 0x400, 0x200];
            ReadOnlySpan<InputGamePadButtons> targets = [InputGamePadButtons.A, InputGamePadButtons.B, InputGamePadButtons.X, InputGamePadButtons.Y, InputGamePadButtons.LeftShoulder, InputGamePadButtons.RightShoulder, InputGamePadButtons.Back, InputGamePadButtons.Start, InputGamePadButtons.DPadUp, InputGamePadButtons.DPadDown, InputGamePadButtons.DPadLeft, InputGamePadButtons.DPadRight];
            InputGamePadButtons result = 0;
            if (!triton && (mask & 0x00400000) != 0) result |= InputGamePadButtons.LeftStick;
            if (!triton && (mask & 0x00040000) != 0) result |= InputGamePadButtons.RightStick;
            for (int i = 0; i < flags.Length; i++)
            {
                if ((mask & flags[i]) != 0)
                {
                    result |= targets[i];
                }
            }

            return result;
        }
    }
}
