#nullable enable annotations
using WindEngine.App.Storage;
using WindEngine;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WindEngine.Platforms.Switch.Homebrew
{
    public sealed class SwitchRegistry : IRegistry
    {
        private readonly object gate = new();
        private readonly string path;
        private readonly JsonObject values;
        private bool dirty;
        private readonly SwitchSaveCommit commit = new();
        public SwitchRegistry(string path)
        {
            this.path = path;
            commit.RecoverFile(path);
            if (File.Exists(path))
            {
                using Stream stream = File.OpenRead(path);
                values = JsonNode.Parse(stream)?.AsObject() ?? new JsonObject();
            }
            else
            {
                values = new JsonObject();
            }
        }

        public bool? GetBool(string name)
        {
            lock (gate)
            {
                return values[name] is JsonValue value && value.TryGetValue(out bool result) ? result : null;
            }
        }

        public int? GetInt(string name)
        {
            lock (gate)
            {
                return values[name] is JsonValue value && value.TryGetValue(out int result) ? result : null;
            }
        }

        public double? GetDouble(string name)
        {
            lock (gate)
            {
                return values[name] is JsonValue value && value.TryGetValue(out double result) ? result : null;
            }
        }

        public void SetBool(string name, bool value)
        {
            lock (gate)
            {
                values[name] = value;
                dirty = true;
            }
        }

        public void SetInt(string name, int value)
        {
            lock (gate)
            {
                values[name] = value;
                dirty = true;
            }
        }

        public void SetDouble(string name, double value)
        {
            lock (gate)
            {
                values[name] = value;
                dirty = true;
            }
        }

        public void SetString(string name, string value)
        {
            lock (gate)
            {
                values[name] = value;
                dirty = true;
            }
        }

        public string? GetString(string name)
        {
            lock (gate)
            {
                return values[name] is JsonValue value && value.TryGetValue(out string result) ? result : null;
            }
        }

        public bool Flush()
        {
            lock (gate)
            {
                if (!dirty)
                {
                    return true;
                }

                try
                {
                    string temporary = path + ".tmp";
                    using (FileStream stream = File.Create(temporary))
                    {
                        using (Utf8JsonWriter writer = new(stream))
                        {
                            values.WriteTo(writer);
                        }

                        stream.Flush(true);
                    }

                    commit.Commit(temporary, path);
                    dirty = false;
                    return true;
                }
                catch (IOException exception)
                {
                    Console.Error.WriteLine("[WIND-NX] settings.error=" + exception);
                    return false;
                }
            }
        }
    }
}
