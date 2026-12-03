namespace WindEngine.Mod.DotNet
{
    public enum DotNetModReferenceKind { Ref, In, Out }

    /// <summary>A typed guest slot available on the game's synchronous import callback thread.</summary>
    public sealed class DotNetModReference
    {
        private readonly int thread = Environment.CurrentManagedThreadId;
        private Func<object>? read;
        private Action<object?>? write;
        public DotNetModAbiType ElementType { get; }
        public DotNetModReferenceKind Kind { get; }

        internal DotNetModReference(DotNetModAbiType parameter, Func<object> read, Action<object?> write)
        {
            ElementType = parameter.Element!;
            Kind = parameter.Kind;
            this.read = read;
            this.write = write;
        }

        /// <summary>Reads or immediately writes the live guest slot, according to its registered direction.</summary>
        public object? Value
        {
            get
            {
                CheckActive();
                if (Kind == DotNetModReferenceKind.Out)
                {
                    throw new InvalidOperationException("An out import parameter is write-only.");
                }

                return read!();
            }
            set
            {
                CheckActive();
                if (Kind == DotNetModReferenceKind.In)
                {
                    throw new InvalidOperationException("An in import parameter is read-only.");
                }

                write!(value);
            }
        }

        internal void Expire()
        {
            read = null;
            write = null;
        }

        private void CheckActive()
        {
            if (Environment.CurrentManagedThreadId != thread || read == null)
            {
                throw new InvalidOperationException("An import reference is only valid on its active callback thread.");
            }
        }
    }
}
