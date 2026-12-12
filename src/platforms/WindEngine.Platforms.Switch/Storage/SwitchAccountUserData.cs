using WindEngine.App.Storage;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Switch.Storage;

internal sealed class SwitchAccountUserData : GameUserData, IDisposable
{
    private readonly Lock gate = new();
    private bool failed, closed;

    [DllImport("__Internal", EntryPoint = "wind_nx_mount_user_save")]
    private static extern uint Mount();
    [DllImport("__Internal", EntryPoint = "wind_nx_commit_user_save")]
    private static extern uint Commit();
    [DllImport("__Internal", EntryPoint = "wind_nx_unmount_user_save")]
    private static extern void Unmount();

    [DllImport("__Internal", EntryPoint = "wind_nx_user_save_length")]
    private static extern int GetLength([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out long length);
    [DllImport("__Internal", EntryPoint = "wind_nx_read_user_save")]
    private static extern unsafe int ReadFile([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte* bytes, nuint size);
    [DllImport("__Internal", EntryPoint = "wind_nx_write_user_save")]
    private static extern unsafe int WriteFile([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte* bytes, nuint size);

    internal SwitchAccountUserData()
    {
        uint error = Mount();
        if (error != 0) throw new IOException($"Cannot mount the game's account save (0x{error:X8}).");
    }

    public override unsafe byte[] Read(string name)
    {
        ValidateName(name);
        lock (gate)
        {
            CheckAvailable();
            string path = "save:/userdata/" + name;
            int status = GetLength(path, out long length);
            if (status == 1) return null;
            if (status != 0) throw new IOException($"Account save lookup failed ({status}).");
            var bytes = new byte[checked((int)length)];
            fixed (byte* data = bytes) status = ReadFile(path, data, (nuint)bytes.Length);
            if (status != 0) throw new IOException($"Account save read failed ({status}).");
            return bytes;
        }
    }

    public override unsafe void Write(string name, ReadOnlySpan<byte> bytes)
    {
        ValidateName(name);
        lock (gate)
        {
            CheckAvailable();
            string path = "save:/userdata/" + name;
            try
            {
                // Horizon journals the entire mount. Close write handles before committing.
                int status;
                fixed (byte* data = bytes) status = WriteFile(path, data, (nuint)bytes.Length);
                if (status != 0) throw new IOException($"Account save write failed ({status}).");
                uint error = Commit();
                if (error != 0) throw new IOException($"Account save commit failed (0x{error:X8}).");
            }
            catch
            {
                // A later commit must never publish the partial transaction. Unmount without committing.
                failed = true;
                Unmount();
                throw;
            }
        }
    }

    private void CheckAvailable()
    {
        ObjectDisposedException.ThrowIf(closed, this);
        if (failed) throw new IOException("Reopen the account save after a failed transaction.");
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (!closed && !failed) Unmount();
            closed = true;
        }
    }
}
