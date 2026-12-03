namespace VmSemantics
{
    public static class EnumIdentityCases
    {
        [Flags]
        private enum Access : int { None, Read = 1, Write = 2, High = int.MinValue }
        private enum Other : int { Read = 1 }
        private enum Unsigned : uint { High = 0x80000000 }
        private enum Wide : ulong { High = 1UL << 63 }
        private enum Tiny : sbyte { Negative = -1 }

        private sealed class Slots<T>
        {
            public T Value;
            public object Box;
        }

        private static bool Is<T>(object value) => value is T;
        private static T Unbox<T>(object value) => (T)value;
        private static object Box<T>(T value) => value;
        private static void Change<T>(ref T value, T replacement) => value = replacement;
        private static bool Rejects<T>(object value)
        {
            try { Unbox<T>(value); return false; }
            catch (InvalidCastException) { return true; }
        }

        public static int Validate()
        {
            var flags = Access.Read | Access.Write | Access.High;
            var first = Box(flags);
            var second = Box(flags);
            if (first == second || !Is<Access>(first) || Is<Other>(first) || Is<int>(first) ||
                !Is<Access?>(first) || Is<int?>(first) || !Is<Enum>(first) ||
                !Is<ValueType>(first) || !Is<IComparable>(first) || !Is<IFormattable>(first) ||
                !Is<IConvertible>(first) || first.GetType() != typeof(Access))
            {
                throw new Exception("Boxed enum identity");
            }

            if (Unbox<int>(first) != unchecked((int)0x80000003) || (int)Unbox<Other>(first) != (int)flags ||
                Unbox<Access>(Box((int)flags)) != flags || !Rejects<Unsigned>(first) ||
                !Rejects<uint>(first) || !Rejects<Access?>(Box((int)flags)) || !Rejects<int?>(first) ||
                !Rejects<Other?>(first) || !Rejects<Access>(Box(Wide.High)) || Unbox<Access?>(first) != flags)
            {
                throw new Exception("Enum unbox and nullable unbox");
            }

            var slot = new Slots<Access?> { Value = flags, Box = first };
            var vector = new Access?[3];
            vector[1] = slot.Value;
            Change(ref vector[2], (Access?)Access.Write);
            if (Box(vector[0]) != null || vector[1].Value != flags || Box(vector[1]).GetType() != typeof(Access) ||
                !Is<Access>(slot.Box) || slot.Box != first || vector[2].GetValueOrDefault() != Access.Write)
            {
                throw new Exception("Generic enum storage");
            }

            var objectArray = new object[] { first, Box((int)flags), Box(flags) };
            if (objectArray[0] != first || objectArray[2] == first || !Is<int>(objectArray[1]) ||
                Is<Access>(objectArray[1]) || Unbox<Access>(objectArray[1]) != flags)
            {
                throw new Exception("Boxed enum in object array");
            }

            var array = new[] { Access.Read, Access.Write, Access.None, Access.High, Access.Read };
            object arrayObject = array;
            if (arrayObject.GetType() != typeof(Access[]) || !Is<Other[]>(arrayObject) ||
                !Is<uint[]>(arrayObject) || Is<object[]>(arrayObject) || Is<Wide[]>(arrayObject))
            {
                throw new Exception("Enum array type");
            }

            var unsignedView = Unbox<uint[]>(arrayObject);
            unsignedView[2] = 0x80000001;
            Change(ref unsignedView[4], 2U);
            if (array[2] != (Access.High | Access.Read) || array[4] != Access.Write ||
                unsignedView[3] != 0x80000000 || Box(array[1]).GetType() != typeof(Access))
            {
                throw new Exception("Enum array view");
            }

            Array dynamicArray = array;
            var stored = dynamicArray.GetValue(1);
            if (stored.GetType() != typeof(Access) || stored == dynamicArray.GetValue(1))
            {
                throw new Exception("Box from Array.GetValue");
            }

            try { dynamicArray.SetValue(2, 1); throw new Exception("Array.SetValue accepted a raw integer"); }
            catch (InvalidCastException) { }
            var longValues = new long[array.Length];
            Array.Copy(array, longValues, array.Length);
            var otherValues = new Other[array.Length];
            Array.Copy(array, otherValues, array.Length);
            if (longValues[3] != int.MinValue || Box(otherValues[1]).GetType() != typeof(Other) ||
                (int)otherValues[2] != (int)array[2])
            {
                throw new Exception("Array.Copy enum conversion");
            }

            var underlying = typeof(Access).GetField("value__");
            underlying.SetValue(stored, 7);
            if ((int)underlying.GetValue(stored) != 7 || Unbox<Access>(stored) != (Access)7 ||
                array[1] != Access.Write || typeof(Access).GetField("Read").GetValue(null).GetType() != typeof(Access))
            {
                throw new Exception("Enum literal and underlying field");
            }

            var wide = Wide.High | (Wide)3;
            var tiny = Unbox<Tiny>(Box((sbyte)-1));
            if (Unbox<ulong>(Box(wide)) != (1UL << 63) + 3 || (ulong)(wide & ~Wide.High) != 3 ||
                (int)tiny != -1 || Unbox<sbyte>(Box(tiny)) != -1 || !Rejects<byte>(Box(tiny)))
            {
                throw new Exception("Enum numeric widths");
            }

            return (int)(flags & ~Access.High) + (int)(wide & ~Wide.High) + (int)array[4];
        }
    }
}
