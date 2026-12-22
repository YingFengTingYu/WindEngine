using System.Globalization;
using System.Text;
using WindEngine.App.Storage;
using static Libnx.Nx;
using NX = Libnx;

namespace WindEngine.Platforms.Switch.Homebrew.Storage;

internal sealed unsafe class SwitchAccountUserData : GameUserData, IDisposable
{
    // Horizon filesystem module 2, descriptions 1 (missing) and 2 (already exists).
    private static readonly uint PathNotFound = MAKERESULT(2, 1);
    private static readonly uint PathAlreadyExists = MAKERESULT(2, 2);
    private readonly Lock gate = new();
    private NX.FsFileSystem save;
    private bool failed, closed;

    internal SwitchAccountUserData()
    {
        ulong program;
        Check(svcGetInfo(&program, InfoType_ProgramId, CUR_PROCESS_HANDLE, 0), "program ID");
        if (!ulong.TryParse(AppContext.GetData("WindSwitchApplicationId") as string, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out ulong applicationId) || applicationId == 0 || program != applicationId)
            throw new IOException("Account saves require the configured application ID to match the running title.");

        Check(accountInitialize(NX.AccountServiceType.AccountServiceType_Application), "initialize");
        try
        {
            NX.AccountUid user;
            Check(accountGetPreselectedUser(&user), "select user");
            if (accountUidIsValid(&user) == 0) throw new IOException("No account selected.");
            // IApplicationFunctions::EnsureSaveData uses this title's NACP sizes on first run.
            Check(serviceDispatchInOut(appletGetServiceSession_Functions(), 20, user, out ulong _), "ensure");
            fixed (NX.FsFileSystem* fs = &save) Check(fsOpen_SaveData(fs, program, user), "open");
        }
        finally { accountExit(); }
    }

    private static byte[] GetPath(string name)
    {
        ValidateName(name);
        return EncodePath("/userdata/" + name);
    }

    private static byte[] EncodePath(string path)
    {
        if (Encoding.UTF8.GetByteCount(path) >= FS_MAX_PATH) throw new PathTooLongException();
        // libnx passes a complete FsPath over IPC.
        byte[] buffer = new byte[FS_MAX_PATH];
        Encoding.UTF8.GetBytes(path, buffer);
        return buffer;
    }

    public override bool Exists(string name)
    {
        byte[] path = GetPath(name);
        lock (gate)
        {
            CheckAvailable();
            NX.FsDirEntryType type;
            fixed (NX.FsFileSystem* fs = &save)
            fixed (byte* p = path)
            {
                uint status = fsFsGetEntryType(fs, p, &type);
                if (R_VALUE(status) == PathNotFound) return false;
                Check(status, "stat");
            }
            return (uint)type == FsDirEntryType_File;
        }
    }

    public override bool Delete(string name)
    {
        byte[] path = GetPath(name);
        lock (gate)
        {
            CheckAvailable();
            fixed (NX.FsFileSystem* fs = &save)
            fixed (byte* p = path)
            {
                uint status = fsFsDeleteFile(fs, p);
                if (R_VALUE(status) == PathNotFound) return false;
                Check(status, "delete");
                try { Check(fsFsCommit(fs), "commit"); }
                catch
                {
                    failed = true;
                    fsFsClose(fs);
                    throw;
                }
            }
            return true;
        }
    }

    public override IReadOnlyList<string> Enumerate(string directory = "")
    {
        var pending = new Stack<string>();
        pending.Push(DirectoryPrefix(directory));
        var result = new List<string>();
        lock (gate)
        {
            CheckAvailable();
            while (pending.Count != 0)
            {
                string prefix = pending.Pop();
                byte[] path = prefix.Length == 0 ? EncodePath("/userdata") : GetPath(prefix[..^1]);
                NX.FsDir dir;
                fixed (NX.FsFileSystem* fs = &save)
                fixed (byte* p = path)
                {
                    uint status = fsFsOpenDirectory(fs, p, FsDirOpenMode_ReadDirs | FsDirOpenMode_ReadFiles, &dir);
                    if (R_VALUE(status) == PathNotFound) continue;
                    Check(status, "list");
                }
                try
                {
                    while (true)
                    {
                        long count;
                        NX.FsDirectoryEntry entry;
                        Check(fsDirRead(&dir, &count, 1, &entry), "read directory");
                        if (count == 0) break;
                        ReadOnlySpan<byte> bytes = entry.name;
                        int end = bytes.IndexOf((byte)0);
                        if (end <= 0) throw new IOException("Invalid account save entry.");
                        string leaf = Encoding.UTF8.GetString(bytes[..end]);
                        ValidateName(leaf);
                        if (entry.type == FsDirEntryType_Dir) pending.Push(prefix + leaf + "/");
                        else if (entry.type == FsDirEntryType_File) result.Add(prefix + leaf);
                    }
                }
                finally { fsDirClose(&dir); }
            }
        }
        result.Sort(StringComparer.Ordinal);
        return result;
    }

    public override byte[] Read(string name)
    {
        byte[] path = GetPath(name);
        lock (gate)
        {
            CheckAvailable();
            NX.FsFile file;
            fixed (NX.FsFileSystem* fs = &save)
            fixed (byte* p = path)
            {
                uint status = fsFsOpenFile(fs, p, FsOpenMode_Read, &file);
                if (R_VALUE(status) == PathNotFound) return null;
                Check(status, "lookup");
            }
            try
            {
                long length;
                Check(fsFileGetSize(&file, &length), "size");
                var bytes = new byte[checked((int)length)];
                if (length != 0)
                {
                    ulong read;
                    fixed (byte* data = bytes)
                        Check(fsFileRead(&file, 0, data, (ulong)length, FsReadOption_None, &read), "read");
                    if (read != (ulong)length) throw new EndOfStreamException();
                }
                return bytes;
            }
            finally { fsFileClose(&file); }
        }
    }

    public override void Write(string name, ReadOnlySpan<byte> bytes)
    {
        byte[] path = GetPath(name);
        lock (gate)
        {
            CheckAvailable();
            fixed (NX.FsFileSystem* fs = &save)
            fixed (byte* p = path)
            {
                try
                {
                    for (int i = 1; p[i] != 0; i++)
                    {
                        if (p[i] != '/') continue;
                        p[i] = 0;
                        uint status = fsFsCreateDirectory(fs, p);
                        p[i] = (byte)'/';
                        if (R_VALUE(status) != PathAlreadyExists) Check(status, "create directory");
                    }
                    uint created = fsFsCreateFile(fs, p, bytes.Length, 0);
                    if (R_VALUE(created) != PathAlreadyExists) Check(created, "create");
                    NX.FsFile file;
                    Check(fsFsOpenFile(fs, p, FsOpenMode_Write, &file), "open");
                    try
                    {
                        if (created != 0) Check(fsFileSetSize(&file, bytes.Length), "resize");
                        if (!bytes.IsEmpty)
                            fixed (byte* data = bytes)
                                Check(fsFileWrite(&file, 0, data, (ulong)bytes.Length, FsWriteOption_Flush), "write");
                    }
                    finally { fsFileClose(&file); }
                    Check(fsFsCommit(fs), "commit");
                }
                catch
                {
                    // Never allow a later commit to publish a partial transaction.
                    failed = true;
                    fsFsClose(fs);
                    throw;
                }
            }
        }
    }

    private static void Check(uint result, string operation)
    {
        if (result != 0) throw new IOException($"Account save {operation} failed (0x{result:X8}).");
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
            if (!closed && !failed)
                fixed (NX.FsFileSystem* fs = &save) fsFsClose(fs);
            closed = true;
        }
    }
}
