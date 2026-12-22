using OpenOrbis;
using WindEngine.App.Storage;
using NativeSave = OpenOrbis.ShadPS4.SaveData;

namespace WindEngine.Platforms.PS4.Homebrew;

/// <summary>One initial-user slot. Release each mount after the small-file transaction so
/// pausing the game or losing power between writes does not leave a save mounted.</summary>
internal sealed unsafe class PS4SaveData : GameUserData, IDisposable
{
    // OpenOrbis v0.5.4 orbis/_types/save_data.h and shadPS4 v.0.21.0 savedata_error.h.
    private const uint ReadOnly = 1, ReadWrite = 2, Create = 4;
    private const int NotFound = unchecked((int)0x809f0008);
    private readonly Lock gate = new();
    private readonly SaveData.OrbisSaveDataDirName directory;
    private readonly int user;
    private readonly ulong blocks;
    private SaveData.OrbisSaveDataMountPoint mount;
    private bool mounted, disposed;

    internal PS4SaveData(string slot, int blocks)
    {
        if (slot == null || slot.Length is < 1 or > 31 ||
            slot.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new ArgumentException("Use 1–31 ASCII letters, digits, hyphens or underscores.", nameof(slot));
        if (blocks is < 96 or > 32768) throw new ArgumentOutOfRangeException(nameof(blocks));
        this.blocks = (ulong)blocks;
        SaveData.OrbisSaveDataDirName name = default;
        for (int i = 0; i < slot.Length; ++i) name.data[i] = (sbyte)slot[i];
        directory = name;
        int initialUser;
        Check(UserService.sceUserServiceGetInitialUser(&initialUser), nameof(UserService.sceUserServiceGetInitialUser));
        if (initialUser < 0) throw new IOException("No signed-in initial user for SaveData.");
        user = initialUser;
        Check(NativeSave.sceSaveDataInitialize3(null), nameof(NativeSave.sceSaveDataInitialize3));
    }

    private PS4UserData Open(bool write)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (mounted) throw new IOException("Previous SaveData mount could not be released.");
        var name = directory;
        NativeSave.OrbisSaveDataMount2 request = new()
        {
            userId = user, dirName = &name, blocks = blocks, mountMode = write ? ReadWrite : ReadOnly
        };
        NativeSave.OrbisSaveDataMountResult result = default;
        int status = NativeSave.sceSaveDataMount2(&request, &result);
        if (status == NotFound)
        {
            if (!write) return null;
            request.mountMode |= Create;
            status = NativeSave.sceSaveDataMount2(&request, &result);
        }
        Check(status, nameof(NativeSave.sceSaveDataMount2));
        mount = result.mountPoint;
        mounted = true;
        var path = new ReadOnlySpan<byte>(result.mountPoint.data, sizeof(SaveData.OrbisSaveDataMountPoint));
        int end = path.IndexOf((byte)0);
        if (end <= 9 || !path.StartsWith("/savedata"u8) || path[9..end].ContainsAnyExceptInRange((byte)'0', (byte)'9'))
            throw new IOException("Invalid SaveData mount path.");
        return new PS4UserData(System.Text.Encoding.ASCII.GetString(path[..end]));
    }

    private void Close()
    {
        if (!mounted) return;
        var point = mount;
        Check(SaveData.sceSaveDataUmount(&point), nameof(SaveData.sceSaveDataUmount));
        mounted = false;
    }

    public override bool Exists(string name)
    {
        ValidateName(name);
        lock (gate)
        {
            try { return Open(write: false)?.Exists(name) ?? false; }
            finally { Close(); }
        }
    }

    public override bool Delete(string name)
    {
        ValidateName(name);
        lock (gate)
        {
            if (!Exists(name)) return false;
            try { return Open(write: true).Delete(name); }
            finally { Close(); }
        }
    }

    public override IReadOnlyList<string> Enumerate(string directory = "")
    {
        DirectoryPrefix(directory);
        lock (gate)
        {
            try { return Open(write: false)?.Enumerate(directory) ?? []; }
            finally { Close(); }
        }
    }

    public override byte[] Read(string name)
    {
        ValidateName(name);
        lock (gate)
        {
            try { return Open(write: false)?.Read(name); }
            finally { Close(); }
        }
    }

    public override void Write(string name, ReadOnlySpan<byte> bytes)
    {
        ValidateName(name);
        lock (gate)
        {
            try { Open(write: true).Write(name, bytes); }
            finally { Close(); }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            Close();
            Check(NativeSave.sceSaveDataTerminate(), nameof(NativeSave.sceSaveDataTerminate));
            disposed = true;
        }
    }

    private static void Check(int status, string operation)
    {
        if (status < 0) throw new IOException($"{operation} returned 0x{status:x8}.");
    }
}
