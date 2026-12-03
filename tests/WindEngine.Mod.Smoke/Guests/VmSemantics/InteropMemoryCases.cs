using System.Runtime.InteropServices;

namespace VmSemantics
{
    public static class InteropMemoryCases
    {
        public static int Validate()
        {
            CheckStringPin();
            var bytes = new byte[] { 5, 6, 7, 8 };
            var strong = GCHandle.Alloc(bytes);
            var weak = GCHandle.Alloc(bytes, GCHandleType.Weak);
            var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            int result;
            try
            {
                var alias = GCHandle.FromIntPtr(GCHandle.ToIntPtr(strong));
                if (alias.Target != bytes || !weak.IsAllocated || weak.Target != bytes)
                {
                    throw new Exception("Guest GCHandle identity");
                }

                var address = pin.AddrOfPinnedObject();
                Marshal.WriteByte(address, 1, 20);
                if (bytes[1] != 20 || Marshal.ReadByte(address + 1) != 20)
                {
                    throw new Exception("Guest pinned storage");
                }

                var heap = Marshal.AllocHGlobal(8);
                try
                {
                    Marshal.Copy(bytes, 0, heap, 4);
                    Marshal.WriteInt32(heap, 4, 0x12345678);
                    heap = Marshal.ReAllocHGlobal(heap, new IntPtr(16));
                    var dest = new byte[4];
                    Marshal.Copy(heap, dest, 0, 4);
                    if (dest[1] != 20 || Marshal.ReadInt32(heap, 4) != 0x12345678)
                    {
                        throw new Exception("Guest reallocation lost data");
                    }

                    result = dest[0] + dest[1] + dest[2] + dest[3];
                }
                finally { Marshal.FreeHGlobal(heap); }
            }
            finally { pin.Free(); weak.Free(); strong.Free(); }
            if (pin.IsAllocated || weak.IsAllocated || strong.IsAllocated)
            {
                throw new Exception("Handle was not released");
            }

            GC.KeepAlive(bytes);
            return result;
        }

        private static unsafe void CheckStringPin()
        {
            const string text = "A\0中🐣";
            var pin = GCHandle.Alloc(text, GCHandleType.Pinned);
            try
            {
                var address = (char*)pin.AddrOfPinnedObject().ToPointer();
                fixed (char* first = text)
                {
                    if (first != address || first[1] != '\0' || first[2] != '中' ||
                        first[3] != text[3] || first[4] != text[4] || first[text.Length] != '\0')
                    {
                        throw new Exception("Guest pinned UTF-16 data");
                    }
                }
                fixed (char* empty = string.Empty)
                    if (empty == null || empty[0] != '\0')
                    {
                        throw new Exception("Guest empty string pin");
                    }

                string absent = null;
                fixed (char* missing = absent)
                    if (missing != null)
                    {
                        throw new Exception("Guest null string pin");
                    }
            }
            finally { pin.Free(); }
        }
    }
}
