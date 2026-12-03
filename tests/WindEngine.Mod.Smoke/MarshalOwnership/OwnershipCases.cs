using System.Runtime.InteropServices;

namespace MarshalOwnership
{
    public static class OwnershipCases
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Record
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string Text;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 2)] public int[] Numbers;
        }

        private static Record Value(string text) => new() { Text = text, Numbers = [13, 25] };

        public static void Borrowed()
        {
            var parent = Marshal.AllocHGlobal(Marshal.SizeOf<Record>());
            var other = Marshal.AllocHGlobal(4);
            try
            {
                Marshal.WriteInt16(other, 0, 65);
                Marshal.WriteInt16(other, 2, 0);
                Marshal.StructureToPtr(Value("owned"), parent, false);
                Marshal.WriteIntPtr(parent, other);
                if (Marshal.PtrToStructure<Record>(parent).Text != "A")
                {
                    throw new Exception("Borrowed UTF-16 text failed.");
                }

                Marshal.DestroyStructure<Record>(parent);
                if (Marshal.ReadInt16(other) != 65)
                {
                    throw new Exception("Destroyed a borrowed allocation.");
                }

                Marshal.DestroyStructure<Record>(parent);
            }
            finally { Marshal.FreeHGlobal(other); Marshal.FreeHGlobal(parent); }
        }

        public static void Rollback()
        {
            var parent = Marshal.AllocHGlobal(Marshal.SizeOf<Record>());
            try
            {
                Marshal.StructureToPtr(Value("old"), parent, false);
                var before = Marshal.ReadIntPtr(parent);
                for (int i = 0; i < 20; i++)
                {
                    try { Marshal.StructureToPtr(new Record { Text = "new", Numbers = [1] }, parent, true); }
                    catch (ArgumentException) { continue; }
                    throw new Exception("Accepted a short fixed array.");
                }
                if (before != Marshal.ReadIntPtr(parent) || Marshal.ReadInt16(before) != 'o' ||
                    Marshal.PtrToStructure<Record>(parent).Numbers[1] != 25)
                {
                    throw new Exception("Rollback altered prior resources.");
                }

                Marshal.DestroyStructure<Record>(parent);
                if (Marshal.ReadIntPtr(parent) != IntPtr.Zero)
                {
                    throw new Exception("Destroy did not clear the owned pointer.");
                }
            }
            finally { Marshal.FreeHGlobal(parent); }
        }

        public static void Reallocate()
        {
            var parent = Marshal.AllocHGlobal(Marshal.SizeOf<Record>());
            Marshal.StructureToPtr(Value("growth"), parent, false);
            var previous = Marshal.ReadIntPtr(parent);
            parent = Marshal.ReAllocHGlobal(parent, (IntPtr)(Marshal.SizeOf<Record>() + 16));
            try
            {
                if (Marshal.ReadIntPtr(parent) != previous || Marshal.PtrToStructure<Record>(parent).Text != "growth")
                {
                    throw new Exception("Reallocation lost the owned child.");
                }

                Marshal.DestroyStructure<Record>(parent);
                if (Marshal.ReadIntPtr(parent) != IntPtr.Zero)
                {
                    throw new Exception("Reallocated owner kept a stale pointer.");
                }
            }
            finally { Marshal.FreeHGlobal(parent); }
        }

        public static void Replace()
        {
            var parent = Marshal.AllocHGlobal(Marshal.SizeOf<Record>());
            IntPtr old;
            try
            {
                Marshal.StructureToPtr(Value("before"), parent, false);
                old = Marshal.ReadIntPtr(parent);
                Marshal.StructureToPtr(Value("after"), parent, true);
                if (Marshal.PtrToStructure<Record>(parent).Text != "after")
                {
                    throw new Exception("Replacement failed.");
                }
                // The harness expects the VM to reject this read before it reaches a host address.
                Marshal.ReadInt16(old);
            }
            finally { Marshal.FreeHGlobal(parent); }
        }

        public static void FreeOwner()
        {
            var parent = Marshal.AllocHGlobal(Marshal.SizeOf<Record>());
            Marshal.StructureToPtr(Value("owned"), parent, false);
            var child = Marshal.ReadIntPtr(parent);
            Marshal.FreeHGlobal(parent);
            Marshal.ReadInt16(child);
        }
    }
}
