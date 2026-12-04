using System.Collections.Concurrent;
using System.ComponentModel;

namespace WindEngine.Mod
{
    /// <summary>A field snapshot transferred between the generated gameplay bridge and mod runtimes.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class ModHookStructValue
    {
        private readonly object?[] fields;

        public ModHookStructValue(string descriptor, object?[] fields) : this(ModHookStructLayout.Parse(descriptor), fields) { }

        internal ModHookStructValue(ModHookStructLayout layout, object?[] fields)
        {
            if (fields.Length != layout.Fields.Length)
            {
                throw new ArgumentException($"'{layout.TypeName}' requires {layout.Fields.Length} fields.");
            }

            Layout = layout;
            this.fields = fields;
        }

        internal ModHookStructLayout Layout { get; }

        public void ValidateLayout(string descriptor)
        {
            if (!StringComparer.Ordinal.Equals(Layout.Descriptor, descriptor))
            {
                throw new InvalidCastException($"Unexpected layout for mod hook structure '{Layout.TypeName}'.");
            }
        }

        public object? GetField(int index) => fields[index];
    }

    internal sealed class ModHookStructLayout
    {
        private static readonly ConcurrentDictionary<string, ModHookStructLayout> layouts = new(StringComparer.Ordinal);

        private ModHookStructLayout(string descriptor)
        {
            Descriptor = descriptor;
            var parts = descriptor.Split('\0');
            TypeName = parts[0];
            Fields = new (string Name, string TypeName)[(parts.Length - 1) / 2];
            for (int i = 0; i < Fields.Length; i++)
            {
                Fields[i] = (parts[2 * i + 1], parts[2 * i + 2]);
            }
        }

        internal string Descriptor { get; }
        internal string TypeName { get; }
        internal (string Name, string TypeName)[] Fields { get; }

        internal static ModHookStructLayout Parse(string descriptor) =>
            layouts.GetOrAdd(descriptor, static text => new ModHookStructLayout(text));

        internal ModHookStructValue Normalize(object? value, string key)
        {
            if (value is not ModHookStructValue snapshot || !ReferenceEquals(snapshot.Layout, this))
            {
                throw new InvalidCastException($"Mod hook '{key}' must return structure '{TypeName}'.");
            }

            var fields = new object?[Fields.Length];
            for (int i = 0; i < fields.Length; i++)
            {
                var field = Fields[i];
                fields[i] = ModValues.ReadHookResult(snapshot.GetField(i), field.TypeName, $"{key}.{field.Name}");
            }

            return new ModHookStructValue(this, fields);
        }
    }
}
