namespace VmSemantics
{
    public static class NullableCases
    {
        private struct Counter : IComparable<Counter>, IEquatable<Counter>
        {
            public int Value;
            public override string ToString() => "counter";
            public int CompareTo(Counter other) => Value.CompareTo(other.Value);
            public bool Equals(Counter other) => Value == other.Value;
        }

        private sealed class Slot<T> where T : struct
        {
            public T? Item;
        }

        private static T RoundTrip<T>(T value) => (T)(object)value;
        private static string Describe<T>(T value) => value.ToString();
        private static T? AsNullable<T>(object value) where T : struct => value as T?;
        private static T? Read<T>(ref T? slot) where T : struct => slot;

        public static int Validate()
        {
            var field = new Slot<Counter>();
            if (field.Item.HasValue || (object)field.Item != null || Describe(field.Item) != string.Empty)
            {
                throw new Exception("Expected a default nullable field to be empty.");
            }
            var original = new Counter { Value = 13 };
            field.Item = new Counter?(original);
            original.Value = 21;
            var array = new Counter?[2];
            array[1] = RoundTrip(field.Item);
            field.Item = null;
            var copy = Read(ref array[1]).Value;
            copy.Value += 5;
            if (array[0].HasValue || array[1].Value.Value != 13 || copy.Value != 18 ||
                Describe(array[1]) != "counter" || field.Item.GetValueOrDefault(original).Value != 21)
            {
                throw new Exception("Nullable struct or array lost value semantics.");
            }
            object boxed = array[1];
            Counter? restored = (Counter?)boxed;
            if (boxed is not Counter || restored.Value.Value != 13 || AsNullable<int>(boxed).HasValue ||
                !AsNullable<bool>(RoundTrip<bool?>(false)).HasValue || (object)RoundTrip<int?>(null) != null)
            {
                throw new Exception("Nullable boxing, unboxing or type test failed.");
            }
            int? number = 17;
            int? missing = null;
            if (missing.GetValueOrDefault() != 0 || missing.GetHashCode() != 0 || !missing.Equals(null) ||
                !number.Equals((object)17) || number.GetHashCode() != 17 || Describe(number) != "17" ||
                Nullable.GetUnderlyingType(typeof(Counter?)) != typeof(Counter) ||
                Nullable.GetUnderlyingType(typeof(int)) != null)
            {
                throw new Exception("Nullable methods returned an unexpected result.");
            }
            if (Nullable.Compare(missing, number) >= 0 || Nullable.Compare(number, missing) <= 0 ||
                Nullable.Compare(array[1], (Counter?)original) >= 0 || !Nullable.Equals(array[1], restored) ||
                Nullable.Equals(number, missing))
            {
                throw new Exception("Nullable equality or ordering failed.");
            }
            int errors = 0;
            try { _ = missing.Value; }
            catch (InvalidOperationException) { errors++; }
            try { _ = (long?)(object)number; }
            catch (InvalidCastException) { errors++; }
            if (errors != 2)
            {
                throw new Exception("Nullable operations must preserve the CLR exception types.");
            }

            return original.Value + copy.Value + restored.Value.Value + number.Value + errors;
        }
    }
}
