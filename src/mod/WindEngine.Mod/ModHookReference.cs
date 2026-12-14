using System.ComponentModel;

namespace WindEngine.Mod
{
    // The original bridge takes the address of Value so reads, writes and aliases
    // behave like ordinary CLR references while it executes.
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class ModHookSlot<T> : IModHookSlot
    {
        public T Value = default!;

        object? IModHookSlot.Read() => Value;
        void IModHookSlot.Write(object? value, string key) => Value = ModValues.Read<T>(value, key, "assign a reference value");
    }

    internal interface IModHookSlot
    {
        object? Read();
        void Write(object? value, string key);
    }

    internal sealed class ModHookReference(IModHookSlot slot, string key)
    {
        private IModHookSlot? activeSlot = slot;
        private IModHookSlot Slot => activeSlot ?? throw new InvalidOperationException("This reference expired when its gameplay hook returned.");

        internal object? Read() => Slot.Read();
        internal void Write(object? value) => Slot.Write(value, key);

        internal static T[] ToScriptArguments<T>(object?[] arguments, Converter<object?, T> convertValue,
            Converter<ModHookReference, T> convertReference)
        {
            Dictionary<ModHookReference, T>? references = null;
            var values = new T[arguments.Length];
            for (int i = 0; i < arguments.Length; i++)
            {
                if (arguments[i] is not ModHookReference reference)
                {
                    values[i] = convertValue(arguments[i]);
                    continue;
                }

                references ??= new();
                if (!references.TryGetValue(reference, out var value))
                {
                    references.Add(reference, value = convertReference(reference));
                }
                values[i] = value;
            }
            return values;
        }

        internal static object? Invoke(Func<object?[], object?> callback, object?[] arguments, string key)
        {
            Dictionary<IModHookSlot, ModHookReference>? references = null;
            object?[] values = arguments;
            for (int i = 0; i < arguments.Length; i++)
            {
                if (arguments[i] is not IModHookSlot storage)
                {
                    continue;
                }

                if (references is null)
                {
                    references = new(PortableLibraryCompat.ReferenceComparer);
                    values = (object?[])arguments.Clone();
                }
                if (!references.TryGetValue(storage, out var reference))
                {
                    references.Add(storage, reference = new ModHookReference(storage, key));
                }
                values[i] = reference;
            }

            try { return callback(values); }
            finally
            {
                if (references is not null)
                {
                    foreach (var reference in references.Values)
                    {
                        reference.activeSlot = null;
                    }
                }
            }
        }
    }
}
