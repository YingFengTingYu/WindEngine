using WindEngine.App.Services;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Windows.Platform;

internal static class Win32FileDialogs
{
    internal static Task<PickedFile?> PickAsync(nint owner)
    {
        string path = Show(owner, null);
        return Task.FromResult(path == null ? null : new PickedFile(Path.GetFileName(path), File.OpenRead(path)));
    }

    internal static async Task<bool> SaveAsync(nint owner, string name, Stream source)
    {
        string path = Show(owner, name);
        if (path == null) return false;
        await FileDialogStorage.SaveAsync(path, source).ConfigureAwait(false);
        return true;
    }

    internal static Task<bool> OpenUrlAsync(Uri url)
    {
        try
        {
            using Process process = Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
            return Task.FromResult(true);
        }
        catch (Win32Exception error) when (error.NativeErrorCode is 2 or 1155)
        {
            return Task.FromResult(false);
        }
    }

    private static unsafe string Show(nint owner, string name)
    {
        char[] buffer = new char[32768];
        if (name != null) name.AsSpan().CopyTo(buffer);
        const string filter = "All files\0*.*\0\0";
        string extension = name == null ? null : Path.GetExtension(name).TrimStart('.');
        fixed (char* file = buffer, filterPointer = filter, extensionPointer = extension)
        {
            OpenFileName dialog = new()
            {
                Size = sizeof(OpenFileName),
                Owner = owner,
                Filter = filterPointer,
                FilterIndex = 1,
                File = file,
                FileCapacity = buffer.Length,
                DefaultExtension = extensionPointer,
                Flags = 0x00080000 | 0x00000800 | 0x00000008 | (name == null ? 0x00001000 : 0x00000002),
            };
            bool accepted = name == null ? GetOpenFileName(ref dialog) : GetSaveFileName(ref dialog);
            if (accepted) return new string(file);
            uint error = CommDlgExtendedError();
            if (error != 0) throw new IOException($"Windows file dialog failed (0x{error:X}).");
            return null;
        }
    }

    [DllImport("comdlg32.dll", EntryPoint = "GetOpenFileNameW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOpenFileName(ref OpenFileName dialog);

    [DllImport("comdlg32.dll", EntryPoint = "GetSaveFileNameW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSaveFileName(ref OpenFileName dialog);

    [DllImport("comdlg32.dll", ExactSpelling = true)]
    private static extern uint CommDlgExtendedError();

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct OpenFileName
    {
        public int Size;
        public nint Owner;
        public nint Instance;
        public char* Filter;
        public char* CustomFilter;
        public int CustomFilterCapacity;
        public int FilterIndex;
        public char* File;
        public int FileCapacity;
        public char* FileTitle;
        public int FileTitleCapacity;
        public char* InitialDirectory;
        public char* Title;
        public int Flags;
        public ushort FileOffset;
        public ushort ExtensionOffset;
        public char* DefaultExtension;
        public nint CustomData;
        public nint Hook;
        public char* TemplateName;
        public nint Reserved;
        public int ReservedCount;
        public int ExtendedFlags;
    }
}
