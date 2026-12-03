namespace RuntimeTypeContracts
{
    public static class Program
    {
        public static void TypeSystem()
        {
            Check(TypeSystemFixture.Run());
            var plain = typeof(PlainParameter<>).GetGenericArguments()[0];
            var other = typeof(ReferenceParameter<>).GetGenericArguments()[0];
            if (plain.IsAssignableFrom(other) || plain.MakeArrayType().IsAssignableFrom(other.MakeArrayType()))
            {
                throw new InvalidOperationException("Unrelated generic parameters at the same position compare equal.");
            }
        }
        public static void PackedMemory() => Check(PackedMemoryFixture.Run());

        public static void AliasedReferences()
        {
            var value = new ExplicitReferences { First = new object() };
            var copy = value;
            object replacement = new();
            ref object alias = ref copy.Alias;
            alias = replacement;
            if (!ReferenceEquals(copy.First, replacement) || ReferenceEquals(value.First, replacement) ||
                !System.Runtime.CompilerServices.Unsafe.AreSame(ref copy.First, ref alias))
            {
                throw new InvalidOperationException("Reference fields did not share the copied union slot.");
            }
        }

        private static void Check(int result)
        {
            if (result != 0)
            {
                throw new InvalidOperationException($"Upstream fixture returned {result}.");
            }
        }

        public static void Main(string[] args)
        {
            switch (args.Single())
            {
                case nameof(TypeSystem): TypeSystem(); break;
                case nameof(PackedMemory): PackedMemory(); break;
                case nameof(AliasedReferences): AliasedReferences(); break;
                default: throw new ArgumentException("Unknown runtime regression.");
            }
        }
    }
}
