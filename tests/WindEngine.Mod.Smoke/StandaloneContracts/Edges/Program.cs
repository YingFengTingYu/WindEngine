using System.Runtime.InteropServices;

namespace MarshalEdges
{
    public static class Program
    {
        [StructLayout(LayoutKind.Explicit, Size = 8)]
        private struct Overlay
        {
            [FieldOffset(0)] public uint Integer;
            [FieldOffset(0)] public float Floating;
            [FieldOffset(4)] public int Tail;
        }

        [StructLayout(LayoutKind.Sequential)]
        private sealed class Position
        {
            public static int Creations;
            public int X;
            public int Y;
            private Position() { Creations++; }
            public static Position Create() => new() { X = 7, Y = -3 };
        }

        public static void ObjectDestination()
        {
            IntPtr data = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Position)));
            try
            {
                var value = Position.Create();
                Marshal.StructureToPtr(value, data, false);
                Marshal.WriteInt32(data, 0, 81);
                int before = Position.Creations;
                Marshal.PtrToStructure(data, (object)value);
                if (value.X != 81 || value.Y != -3 || Position.Creations != before)
                {
                    throw new Exception("Existing class destination.");
                }

                var created = Marshal.PtrToStructure<Position>(data)!;
                if (created.X != 81 || Position.Creations != before + 1)
                {
                    throw new Exception("Private parameterless marshal constructor.");
                }

                Marshal.DestroyStructure<Position>(data);
            }
            finally { Marshal.FreeHGlobal(data); }
        }

        public static void AliasedFields()
        {
            IntPtr data = Marshal.AllocHGlobal(8);
            try
            {
                var item = new Overlay { Floating = 1, Integer = 0x40000000, Tail = 14 };
                if (item.Floating != 2)
                {
                    throw new Exception("Explicit fields lost write order.");
                }

                Marshal.StructureToPtr(item, data, false);
                if (Marshal.ReadInt32(data) != 0x40000000)
                {
                    throw new Exception("Explicit field bytes.");
                }

                var copy = Marshal.PtrToStructure<Overlay>(data);
                copy.Integer = 0x40400000;
                if (copy.Floating != 3 || item.Floating != 2 || copy.Tail != 14)
                {
                    throw new Exception("Copy or overlapping readback.");
                }

                Marshal.DestroyStructure<Overlay>(data);
            }
            finally { Marshal.FreeHGlobal(data); }
        }

        // These two selectors are executed only against the bounded guest heap.
        public static void ShortRegion() => Marshal.StructureToPtr(123, Marshal.AllocHGlobal(3), false);
        public static void ReleasedRegion()
        {
            var pointer = Marshal.AllocHGlobal(sizeof(int));
            Marshal.FreeHGlobal(pointer);
            _ = Marshal.PtrToStructure<int>(pointer);
        }

        public static void Main()
        {
            ObjectDestination();
            AliasedFields();
        }
    }
}
