namespace WindEngine.Platforms.Windows
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using WindEngine;

    internal sealed class WindowsGamepadMappingProfile
    {
        public string Name { get; set; } = "";
        public string Bindings { get; set; } = WindowsGamepadMappings.DefaultBindings;
        public float Deadzone { get; set; }
    }

    internal sealed class WindowsGamepadMappingFile
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, WindowsGamepadMappingProfile> Profiles { get; set; } = new(StringComparer.Ordinal);
    }

    [JsonSerializable(typeof(WindowsGamepadMappingFile))]
    [JsonSourceGenerationOptions(WriteIndented = true)]
    internal partial class WindowsGamepadMappingJson : JsonSerializerContext
    {
    }

    // 对所有后端产生的统一快照应用重映射，不混用 DirectInput 与厂商 HID 的原始按钮编号。
    internal sealed class WindowsGamepadMappings
    {
        internal const string DefaultBindings = "a:b0,b:b1,x:b2,y:b3,back:b4,start:b5,leftshoulder:b6,rightshoulder:b7,dpup:b8,dpdown:b9,dpleft:b10,dpright:b11,leftstick:b12,rightstick:b13,leftx:a0,lefty:a1,rightx:a2,righty:a3,lefttrigger:a4,righttrigger:a5,";
        private readonly string path;
        private WindowsGamepadMappingFile settings = new();
        private readonly Dictionary<string, SdlGamepadMapping> compiled = new(StringComparer.Ordinal);
        private static readonly InputGamePadButtons[] buttonOrder = [InputGamePadButtons.A, InputGamePadButtons.B, InputGamePadButtons.X, InputGamePadButtons.Y, InputGamePadButtons.Back, InputGamePadButtons.Start, InputGamePadButtons.LeftShoulder, InputGamePadButtons.RightShoulder, InputGamePadButtons.DPadUp, InputGamePadButtons.DPadDown, InputGamePadButtons.DPadLeft, InputGamePadButtons.DPadRight, InputGamePadButtons.LeftStick, InputGamePadButtons.RightStick];
        internal int Revision { get; private set; }
        internal string LoadError { get; private set; }

        internal WindowsGamepadMappings(string path)
        {
            this.path = path;
            Reload();
        }

        internal WindowsGamepadMappingProfile GetProfile(string key)
        {
            WindowsGamepadMappingProfile value = this.settings.Profiles.GetValueOrDefault(key) ?? this.settings.Profiles.GetValueOrDefault("*") ?? new();
            return new()
            {
                Name = value.Name,
                Bindings = value.Bindings,
                Deadzone = value.Deadzone
            };
        }

        internal void Reload()
        {
            this.compiled.Clear();
            this.settings = new();
            LoadError = null;
            try
            {
                if (string.IsNullOrWhiteSpace(this.path))
                {
                    throw new IOException("The LocalApplicationData path is unavailable.");
                }

                if (!File.Exists(this.path))
                {
                    return;
                }

                if (new FileInfo(this.path).Length > 1024 * 1024)
                {
                    throw new FormatException("Gamepad settings file is too large.");
                }

                WindowsGamepadMappingFile loaded = JsonSerializer.Deserialize(File.ReadAllText(this.path), WindowsGamepadMappingJson.Default.WindowsGamepadMappingFile);
                if (loaded?.Version != 1 || loaded.Profiles == null || loaded.Profiles.Count > 128)
                {
                    throw new FormatException("Unsupported gamepad settings format.");
                }

                foreach (KeyValuePair<string, WindowsGamepadMappingProfile> entry in loaded.Profiles)
                {
                    Validate(entry.Key, entry.Value);
                    this.compiled.Add(entry.Key, Compile(entry.Value));
                }

                this.settings = loaded;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or ArgumentException)
            {
                LoadError = ex.Message;
                this.compiled.Clear();
                this.settings = new();
            }
            finally
            {
                Revision++;
            }
        }

        internal void Save(string key, WindowsGamepadMappingProfile profile)
        {
            if (string.IsNullOrWhiteSpace(this.path))
            {
                throw new IOException("The LocalApplicationData path is unavailable.");
            }

            Validate(key, profile);
            SdlGamepadMapping mapping = Compile(profile);
            WindowsGamepadMappingFile next = new()
            {
                Profiles = new(this.settings.Profiles, StringComparer.Ordinal)
            };
            next.Profiles[key] = new()
            {
                Name = profile.Name,
                Bindings = profile.Bindings,
                Deadzone = profile.Deadzone
            };
            string directory = Path.GetDirectoryName(Path.GetFullPath(this.path));
            Directory.CreateDirectory(directory);
            string temporary = this.path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(next, WindowsGamepadMappingJson.Default.WindowsGamepadMappingFile), new System.Text.UTF8Encoding(false));
            File.Move(temporary, this.path, true);
            this.settings = next;
            this.compiled[key] = mapping;
            LoadError = null;
            Revision++;
        }

        private static void Validate(string key, WindowsGamepadMappingProfile profile)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 256 || profile == null || profile.Bindings == null || profile.Bindings.Length > 16384 || profile.Name?.Length > 256 || !float.IsFinite(profile.Deadzone) || profile.Deadzone < 0 || profile.Deadzone > 0.95f)
            {
                throw new FormatException("Invalid gamepad mapping or deadzone.");
            }
        }

        private static SdlGamepadMapping Compile(WindowsGamepadMappingProfile profile) => new("00000000000000000000000000000000,User," + profile.Bindings);
        internal InputGamePadState Apply(string key, InputGamePadState state)
        {
            if (!state.IsConnected)
            {
                return state;
            }

            string selected = this.compiled.ContainsKey(key) ? key : "*";
            if (!this.compiled.TryGetValue(selected, out SdlGamepadMapping mapping))
            {
                return state;
            }

            Span<byte> buttons = stackalloc byte[buttonOrder.Length];
            for (int i = 0; i < buttons.Length; i++)
            {
                buttons[i] = (state.Buttons & buttonOrder[i]) != 0 ? (byte)1 : (byte)0;
            }

            Span<int> axes = stackalloc int[6]
            {
                Axis(state.LeftStick.X),
                Axis(-state.LeftStick.Y),
                Axis(state.RightStick.X),
                Axis(-state.RightStick.Y),
                (int)(Math.Clamp(state.LeftTrigger, 0, 1) * 65535) - 32768,
                (int)(Math.Clamp(state.RightTrigger, 0, 1) * 65535) - 32768
            };
            InputGamePadState mapped = mapping.Convert(state.DeviceId, axes, buttons, []);
            float deadzone = this.settings.Profiles[selected].Deadzone;
            return mapped with
            {
                Type = state.Type,
                LeftStick = Deadzone(mapped.LeftStick, deadzone),
                RightStick = Deadzone(mapped.RightStick, deadzone)
            };
        }

        private static int Axis(float value) => (int)(Math.Clamp(value, -1, 1) * (value < 0 ? 32768 : 32767));
        private static InputPoint Deadzone(InputPoint point, float amount) => new(DeadzoneAxis(point.X, amount), DeadzoneAxis(point.Y, amount));
        private static float DeadzoneAxis(float value, float amount) => MathF.Abs(value) <= amount ? 0 : MathF.Sign(value) * (MathF.Abs(value) - amount) / (1 - amount);
    }
}
