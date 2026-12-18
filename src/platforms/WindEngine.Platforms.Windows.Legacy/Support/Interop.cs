using System;
using System.Runtime.InteropServices;

// Separate desktop-only support library. No unmanaged bridge is installed.
namespace ILBackport.Desktop
{
    public static class SystemLibrary
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern IntPtr LoadLibraryW(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
        static extern IntPtr GetProcAddress(IntPtr module, string symbol);
        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern bool FreeLibrary(IntPtr module);

        public static bool TryLoad(string name, out IntPtr module)
        {
            if (name == System.IO.Path.Combine(Environment.SystemDirectory, "d3d10.dll") ||
                name == System.IO.Path.Combine(Environment.SystemDirectory, "d3d10_1.dll") ||
                name == System.IO.Path.Combine(Environment.SystemDirectory, "d3d8.dll") ||
                name == System.IO.Path.Combine(Environment.SystemDirectory, "opengl32.dll"))
            {
                module = LoadLibraryW(name);
                return module != IntPtr.Zero;
            }
            if (name != "d3d9.dll" && name != "xinput1_4.dll" && name != "xinput1_3.dll" && name != "xinput9_1_0.dll")
                throw new NotSupportedException(name);
            module = LoadLibraryW(System.IO.Path.Combine(Environment.SystemDirectory, name));
            return module != IntPtr.Zero;
        }

        public static bool TryGetExport(IntPtr module, string name, out IntPtr address)
        {
            address = GetProcAddress(module, name);
            return address != IntPtr.Zero;
        }

        public static void Free(IntPtr module) { FreeLibrary(module); }
    }
}
