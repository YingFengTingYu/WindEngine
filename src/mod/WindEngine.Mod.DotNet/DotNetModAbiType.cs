namespace WindEngine.Mod.DotNet
{
    /// <summary>One fixed-width numeric field in a registered by-value import structure.</summary>
    public readonly record struct DotNetModAbiField(string Name, Type Type, int Offset);

    /// <summary>A scalar or a game-declared, fixed-layout structure in a registered import signature.</summary>
    public sealed class DotNetModAbiType
    {
        internal IReadOnlyDictionary<string, DotNetModAbiField>? Fields { get; }
        internal bool IsStruct => Fields != null;
        internal Type? ScalarType { get; }
        internal DotNetModAbiType? Element { get; }
        internal DotNetModReferenceKind Kind { get; }
        internal string Key { get; }
        public string TypeName { get; }
        public string? AssemblyFullName { get; }
        public int Size { get; }

        private DotNetModAbiType(Type scalar)
        {
            ArgumentNullException.ThrowIfNull(scalar);
            if (scalar != typeof(void) && scalar != typeof(string) && scalar != typeof(bool) && Width(scalar) == 0)
            {
                throw new ArgumentException("Expected a scalar import type or an explicit ABI layout.", nameof(scalar));
            }

            TypeName = scalar.FullName!;
            Key = TypeName;
            ScalarType = scalar;
        }

        private DotNetModAbiType(DotNetModAbiType element, DotNetModReferenceKind kind)
        {
            ArgumentNullException.ThrowIfNull(element);
            if (!element.IsStruct && (element.ScalarType == null || Width(element.ScalarType) == 0))
            {
                throw new ArgumentException("A reference requires a fixed-width numeric scalar or an explicit structure layout.", nameof(element));
            }

            Element = element;
            Kind = kind;
            TypeName = element.TypeName + "&";
            AssemblyFullName = element.AssemblyFullName;
            Key = ReferenceKey(kind, element.Key);
        }

        private DotNetModAbiType(string assemblyFullName, string typeName, int size, DotNetModAbiField[] fields)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(assemblyFullName);
            ArgumentException.ThrowIfNullOrWhiteSpace(typeName);
            ArgumentNullException.ThrowIfNull(fields);
            if (size is < 1 or > ManagedVm.MaxBlockBytes)
            {
                throw new ArgumentOutOfRangeException(nameof(size));
            }

            if (fields.Length == 0)
            {
                throw new ArgumentException("An import structure requires at least one field.", nameof(fields));
            }

            var members = new Dictionary<string, DotNetModAbiField>(StringComparer.Ordinal);
            foreach (var field in fields)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(field.Name);
                int width = Width(field.Type);
                if (width == 0 || field.Offset < 0 || field.Offset > size - width)
                {
                    throw new ArgumentException($"Invalid ABI type or offset for '{field.Name}'.", nameof(fields));
                }

                members.Add(field.Name, field);
            }
            int end = 0;
            foreach (var field in members.Values.OrderBy(f => f.Offset))
            {
                if (field.Offset < end)
                {
                    throw new ArgumentException("Overlapping ABI fields are not supported.", nameof(fields));
                }

                end = field.Offset + Width(field.Type);
            }
            Fields = members;
            Size = size;
            TypeName = typeName;
            AssemblyFullName = assemblyFullName;
            Key = StructKey(assemblyFullName, typeName);
        }

        public static implicit operator DotNetModAbiType(Type scalar) => new(scalar);

        /// <summary>Registers a readable and writable managed reference parameter.</summary>
        public static DotNetModAbiType Ref(DotNetModAbiType element) => new(element, DotNetModReferenceKind.Ref);
        /// <summary>Registers a read-only managed reference parameter.</summary>
        public static DotNetModAbiType In(DotNetModAbiType element) => new(element, DotNetModReferenceKind.In);
        /// <summary>Registers a write-only managed reference parameter.</summary>
        public static DotNetModAbiType Out(DotNetModAbiType element) => new(element, DotNetModReferenceKind.Out);

        internal static string ReferenceKey(DotNetModReferenceKind kind, string element) => $"&{kind}:{element}";

        /// <summary>Describes every instance field by its metadata name, scalar type and byte offset.</summary>
        public static DotNetModAbiType Struct(string assemblyFullName, string typeName, int size, params DotNetModAbiField[] fields) =>
            new(assemblyFullName, typeName, size, fields);

        internal static string StructKey(string assembly, string name) => $"[{assembly.Length}]{assembly}{name}";
        internal static int Width(Type type) => type == typeof(byte) || type == typeof(sbyte) ? 1 :
            type == typeof(short) || type == typeof(ushort) ? 2 :
            type == typeof(int) || type == typeof(uint) || type == typeof(float) ? 4 :
            type == typeof(long) || type == typeof(ulong) || type == typeof(double) ? 8 : 0;

        /// <summary>Creates an independent little-endian value for this layout. Padding bytes are cleared.</summary>
        public DotNetModStructValue CreateValue(ReadOnlySpan<byte> bytes)
        {
            if (Fields == null)
            {
                throw new InvalidOperationException("A scalar has no structure layout.");
            }

            if (bytes.Length != Size)
            {
                throw new ArgumentException($"Expected {Size} bytes for '{TypeName}'.", nameof(bytes));
            }

            var copy = new byte[Size];
            foreach (var field in Fields.Values)
            {
                bytes.Slice(field.Offset, Width(field.Type)).CopyTo(copy.AsSpan(field.Offset));
            }

            return new(this, copy);
        }
    }

    /// <summary>An immutable, by-value copy passed to or returned by a registered game API.</summary>
    public sealed class DotNetModStructValue
    {
        private readonly byte[] bytes;
        public DotNetModAbiType Layout { get; }
        public ReadOnlySpan<byte> Bytes => bytes;

        internal DotNetModStructValue(DotNetModAbiType layout, byte[] bytes)
        {
            Layout = layout;
            this.bytes = bytes;
        }
    }
}
