using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input.Sdl
{
    using WindEngine;
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // 根据 SDL 3.4.16 SDL_PrivateParseGamepadElement、SDL_GetGamepadAxis/Button 移植。
    // C# 快照实现；来源固定版本和 zlib 许可见 SdlDirectInputDatabase.g.cs、licenses/components/SDL-Input/SDL-License.txt。
    internal sealed class SdlGamepadMapping
    {
        private readonly record struct Binding(int Output, char Input, int Index, int Mask, int InputMin, int InputMax, int OutputMin, int OutputMax);
        private readonly Binding[] bindings;
        private static readonly string[] outputs = ["a", "b", "x", "y", "back", "start", "leftshoulder", "rightshoulder", "dpup", "dpdown", "dpleft", "dpright", "leftstick", "rightstick", "leftx", "lefty", "rightx", "righty", "lefttrigger", "righttrigger"];
        private static readonly InputGamePadButtons[] buttons = [InputGamePadButtons.A, InputGamePadButtons.B, InputGamePadButtons.X, InputGamePadButtons.Y, InputGamePadButtons.Back, InputGamePadButtons.Start, InputGamePadButtons.LeftShoulder, InputGamePadButtons.RightShoulder, InputGamePadButtons.DPadUp, InputGamePadButtons.DPadDown, InputGamePadButtons.DPadLeft, InputGamePadButtons.DPadRight, InputGamePadButtons.LeftStick, InputGamePadButtons.RightStick];
        internal string Name { get; }

        internal SdlGamepadMapping(string line)
        {
            string[] fields = line.Split(',');
            if (fields.Length < 3)
            {
                throw new FormatException("Invalid SDL gamepad mapping.");
            }

            Name = fields[1];
            List<Binding> parsed = [];
            for (int i = 2; i < fields.Length; i++)
            {
                string[] pair = fields[i].Split(':', 2);
                if (pair.Length != 2)
                {
                    continue;
                }

                string output = pair[0].Trim();
                int direction = output.StartsWith('-') ? -1 : output.StartsWith('+') ? 1 : 0;
                if (direction != 0)
                {
                    output = output[1..];
                }

                int target = Array.IndexOf(outputs, output);
                if (target < 0)
                {
                    continue;
                } // 元数据、摇杆按下等本游戏未消费的输出。

                string input = pair[1].Trim();
                if (input.Length == 0)
                {
                    continue;
                } // SDL 空绑定表示该输出未映射。

                int half = input.StartsWith('-') ? -1 : input.StartsWith('+') ? 1 : 0;
                if (half != 0)
                {
                    input = input[1..];
                }

                bool invert = input.EndsWith('~');
                if (invert)
                {
                    input = input[..^1];
                }

                int min = half == 0 ? -32768 : 0;
                int max = half == -1 ? -32768 : 32767;
                if (invert)
                {
                    (min, max) = (max, min);
                }

                int outMin = target >= 18 || direction != 0 ? 0 : -32768;
                int outMax = direction == -1 && target < 18 ? -32768 : 32767;
                if (input.Length < 2)
                {
                    throw new FormatException($"Invalid SDL binding: {fields[i]}");
                }

                string[] indices = input[1..].Split('.');
                if (!int.TryParse(indices[0], NumberStyles.None, CultureInfo.InvariantCulture, out int index) || input[0] is not ('a' or 'b' or 'h') || index < 0)
                {
                    throw new FormatException($"Invalid SDL binding: {fields[i]}");
                }

                int mask = 0;
                if (input[0] == 'h' && (indices.Length != 2 || !int.TryParse(indices[1], out mask) || mask <= 0 || mask > 15))
                {
                    throw new FormatException($"Invalid SDL hat binding: {fields[i]}");
                }

                Binding binding = new(target, input[0], index, mask, min, max, outMin, outMax);
                if (!parsed.Contains(binding))
                {
                    parsed.Add(binding);
                }
            }

            this.bindings = parsed.ToArray();
        }

        internal InputGamePadState Convert(int id, ReadOnlySpan<int> axes, ReadOnlySpan<byte> pressed, ReadOnlySpan<byte> hats)
        {
            Span<int> values = stackalloc int[20];
            values.Clear();
            foreach (Binding b in this.bindings)
            {
                int value;
                if (b.Input == 'a')
                {
                    if ((uint)b.Index >= (uint)axes.Length)
                    {
                        continue;
                    }

                    int raw = axes[b.Index];
                    if (raw < Math.Min(b.InputMin, b.InputMax) || raw > Math.Max(b.InputMin, b.InputMax))
                    {
                        continue;
                    }

                    if (b.Output < buttons.Length)
                    {
                        int threshold = b.InputMin + (b.InputMax - b.InputMin) / 2;
                        value = (b.InputMin < b.InputMax ? raw >= threshold : raw <= threshold) ? 1 : 0;
                    }
                    else
                    {
                        value = b.InputMin == b.OutputMin && b.InputMax == b.OutputMax ? raw : b.OutputMin + (int)((float)(raw - b.InputMin) / (b.InputMax - b.InputMin) * (b.OutputMax - b.OutputMin));
                    }
                }
                else
                {
                    bool down = b.Input == 'b' ? (uint)b.Index < (uint)pressed.Length && pressed[b.Index] != 0 : (uint)b.Index < (uint)hats.Length && (hats[b.Index] & b.Mask) != 0;
                    value = down ? b.Output < buttons.Length ? 1 : b.OutputMax : 0;
                }

                // SDL 按钮合并所有绑定，轴取第一个有效非零绑定，允许 +/- 半轴组合。
                if (b.Output < buttons.Length)
                {
                    values[b.Output] |= value;
                }
                else if (values[b.Output] == 0)
                {
                    values[b.Output] = value;
                }
            }

            InputGamePadButtons result = InputGamePadButtons.None;
            for (int i = 0; i < buttons.Length; i++)
            {
                if (values[i] != 0)
                {
                    result |= buttons[i];
                }
            }

            return new InputGamePadState(id, result, new InputPoint(Normalize(values[14]), -Normalize(values[15])), values[18] / 32767f, values[19] / 32767f, new InputPoint(Normalize(values[16]), -Normalize(values[17])));
        }

        private static float Normalize(int value) => value < 0 ? value / 32768f : value / 32767f;
        internal static SdlGamepadMapping Find(ushort vendor, ushort product, string deviceName, ushort crc, string overrides = null)
        {
            // DirectInput 的 SDL GUID 使用 USB 总线标记、版本 0、驱动签名 0，即使设备走蓝牙。
            string key = $"03000000{vendor & 255:x2}{vendor >> 8:x2}0000{product & 255:x2}{product >> 8:x2}000000000000";
            string best = FindLine(SdlDirectInputDatabase.Mappings, key, crc);
            if (overrides != null)
            {
                string custom = FindLine(overrides, key, crc);
                if (custom != null)
                {
                    try
                    {
                        return new SdlGamepadMapping(custom);
                    }
                    catch (FormatException)
                    {
                    }
                }
            }

            return best == null ? null : new SdlGamepadMapping(best);
        }

        private static string FindLine(string source, string guid, ushort crc)
        {
            string best = null;
            int bestScore = -1;
            foreach (string item in source.Split('\n'))
            {
                string line = item.Trim();
                if (line.Length < 34 || line[32] != ',' || line.StartsWith('#'))
                {
                    continue;
                }

                string key = line[..32].ToLowerInvariant();
                bool validGuid = true;
                foreach (char c in key)
                {
                    if (!Uri.IsHexDigit(c))
                    {
                        validGuid = false;
                        break;
                    }
                }

                if (!validGuid)
                {
                    continue;
                }

                // 上游允许版本通配，但不同平台/后端签名不互相套用。
                if (key[..4] != guid[..4] || key[8..24] != guid[8..24] || key[28..] != "0000")
                {
                    continue;
                }

                if (line.Contains("platform:") && !line.Contains("platform:Windows,"))
                {
                    continue;
                }

                // 协议层先统一为位置布局；素材映射由 DirectInputMapping 在转换完成后应用。
                if (line.Contains("hint:") && !line.Contains("hint:!SDL_GAMECONTROLLER_USE_BUTTON_LABELS:=1,"))
                {
                    continue;
                }

                int score = key[24..28] == "0000" ? 1 : 0;
                if (key[4..8] != "0000")
                {
                    ushort embedded = (ushort)(byte.Parse(key[4..6], NumberStyles.HexNumber) | byte.Parse(key[6..8], NumberStyles.HexNumber) << 8);
                    if (embedded != crc)
                    {
                        continue;
                    }

                    score += 2;
                }

                int marker = line.IndexOf(",crc:", StringComparison.Ordinal);
                if (marker >= 0)
                {
                    int end = line.IndexOf(',', marker + 5);
                    string hex = end < 0 ? line[(marker + 5)..] : line[(marker + 5)..end];
                    if (!ushort.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort expected) || crc != expected)
                    {
                        continue;
                    }

                    score += 2;
                }

                if (score >= bestScore)
                {
                    best = line;
                    bestScore = score;
                }
            }

            return best;
        }

        internal static ushort NameCrc(string name)
        {
            ushort crc = 0;
            foreach (byte value in Encoding.UTF8.GetBytes(name ?? string.Empty))
            {
                crc ^= value;
                for (int bit = 0; bit < 8; bit++)
                {
                    crc = (ushort)((crc >> 1) ^ ((crc & 1) != 0 ? 0xA001 : 0));
                }
            }

            return crc;
        }

        internal static string LoadOverrides()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "gamecontrollerdb.txt");
            try
            {
                return File.Exists(path) && new FileInfo(path).Length <= 1024 * 1024 ? File.ReadAllText(path) : null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
