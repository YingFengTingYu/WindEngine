using System.Runtime.InteropServices;

namespace VmSemantics
{
    public static unsafe class IndirectCases
    {
        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct Packed { public byte Tag; public int Number; public short Tail; }
        [StructLayout(LayoutKind.Explicit, Size = 13)]
        private struct Overlay
        {
            [FieldOffset(0)] public int Count;
            [FieldOffset(8)] public byte Tag;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Nested { public Packed Item; public byte End; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Generic<T> where T : unmanaged { public byte Tag; public T Data; }
        private static delegate* managed<int, int> apply;
        private static int cell;
        private static int Double(int n) => n * 2;
        private static T Identity<T>(T n) => n;
        private static ref int At(ref int value) => ref value;
        private static int Use(delegate* managed<int, int> op, int n) => op(n);
        private static int Size<T>() where T : unmanaged => sizeof(T);
        private static void Write(TypedReference value, int n) => __refvalue(value, int) = n;
        private static bool Is<T>(ref T value) => __reftype(__makeref(value)) == typeof(T);

        public static int Validate()
        {
            if (apply != null)
            {
                throw new Exception("Default function handle");
            }

            apply = &Double;
            int doubled = Use(apply, 5);
            apply = &Identity<int>;
            if (Use(apply, 13) != 13 || doubled != 10)
            {
                throw new Exception("Managed calli");
            }

            apply = null;
            delegate* managed<ref int, ref int> byref = &At;
            ref int alias = ref byref(ref cell);
            alias = 8;
            TypedReference typed = __makeref(cell);
            if (__reftype(typed) != typeof(int) || TypedReference.GetTargetType(typed) != typeof(int) ||
                !TypedReference.TargetTypeToken(typed).Equals(typeof(int).TypeHandle))
            {
                throw new Exception("Typed reference type");
            }

            Write(typed, 17);
            if (alias != 17 || (int)TypedReference.ToObject(typed) != 17 || !Is(ref alias))
            {
                throw new Exception("Typed reference alias");
            }

            try { _ = __refvalue(typed, long); throw new Exception("Accepted wrong typed reference"); }
            catch (InvalidCastException) { }
            string[] strings = ["previous"];
            TypedReference str = __makeref(strings[0]);
            __refvalue(str, string) = "changed";
            if ((string)TypedReference.ToObject(str) != "changed" || strings[0] != "changed")
            {
                throw new Exception("Typed reference array element");
            }

            if (Size<Packed>() != 8 || Size<Overlay>() != 13 || Size<Nested>() != 10 || Size<Generic<int>>() != 8)
            {
                throw new Exception("Managed struct layout");
            }

            int local = 23;
            int* fromLocal = &local;
            int* again = &local;
            if (fromLocal == null || fromLocal != again || *fromLocal != 23 || (int*)3 <= (int*)2)
            {
                throw new Exception("Pointer numbers and managed addresses");
            }

            if ((new IntPtr(100) - 9).ToInt32() != 91 || new UIntPtr(7).ToUInt64() != 7)
            {
                throw new Exception("Native-sized integer values");
            }

            byte* buffer = stackalloc byte[12];
            *(int*)(buffer + 1) = 0x12345678;
            byte[] bytes = new byte[8];
            fixed (byte* data = bytes)
            {
                *(int*)(data + 2) = *(int*)(buffer + 1);
                if (data + 5 - data != 5 || data + 1 >= data + 5)
                {
                    throw new Exception("Guest pointer arithmetic");
                }
            }
            if (bytes[2] != 0x78 || bytes[5] != 0x12)
            {
                throw new Exception("Aliased block storage");
            }

            return alias + doubled + Size<Packed>();
        }
    }
}
