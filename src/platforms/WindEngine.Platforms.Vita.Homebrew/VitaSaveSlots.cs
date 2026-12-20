using System.Text;
using WindEngine.Input;

namespace WindEngine.Platforms.Vita.Homebrew;

public sealed record VitaSaveSlotInfo(string Title, string Subtitle, string Detail, int Length);

/// <summary>Optional AppUtil slot storage for this title, separate from Application.Storage.
/// The slot user parameter holds the logical payload length. Use the host thread.</summary>
public sealed unsafe class VitaSaveSlots
{
    // SCE_APPUTIL_SAVEDATA_DATA_SAVE_MODE_FILE_TRUNCATE. VitaSDK only names FILE (0) and DIRECTORY (2).
    private const uint FileTruncate = 1;
    private readonly VitaHost host;
    internal VitaSaveSlots(VitaHost host) => this.host = host;

    public VitaSaveSlotInfo? GetInfo(uint id)
    {
        host.VerifySaveAccess();
        SceAppUtilSaveDataSlotParam param = default;
        int rc = sceAppUtilSaveDataSlotGetParam(id, &param, null);
        if ((uint)rc == (uint)SceAppUtilErrorCode.SCE_APPUTIL_ERROR_SAVEDATA_SLOT_NOT_FOUND) return null;
        Check(rc, "get metadata");
        if (param.userParam <= 0 || param.title[0] == 0) throw new InvalidDataException("Missing Vita save slot metadata.");
        return new(Text(param.title), Text(param.subTitle), Text(param.detail), param.userParam);
    }

    /// <summary>Write one non-empty payload and its slot metadata together. Replaces this slot.</summary>
    public void Write(uint id, ReadOnlySpan<byte> payload, string title, string subtitle = "", string detail = "")
    {
        host.VerifySaveAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (payload.IsEmpty) throw new ArgumentException("Empty save.", nameof(payload));
        SceAppUtilSaveDataSlotParam param = new() { userParam = payload.Length, sizeKB = ((uint)payload.Length + 1023) / 1024 };
        Put(title, param.title);
        Put(subtitle, param.subTitle);
        Put(detail, param.detail);
        SceAppUtilSaveDataFileSlot slot = new() { id = id, slotParam = &param };
        fixed (byte* path = Encoding.UTF8.GetBytes($"wind{id}.bin\0"), data = payload)
        {
            SceAppUtilSaveDataFile file = new()
            {
                filePath = path, buf = data, bufSize = (uint)payload.Length,
                mode = FileTruncate
            };
            uint required = 0;
            int rc = sceAppUtilSaveDataDataSave(&slot, &file, 1, null, &required);
            if (rc < 0 && required > 0) throw new IOException($"Vita save needs {required} KiB (0x{rc:x8}).");
            Check(rc, "write");
        }
    }

    /// <summary>Read one complete payload. Returns zero for an empty slot.</summary>
    public int Read(uint id, Span<byte> destination)
    {
        var info = GetInfo(id);
        if (info == null) return 0;
        if (destination.Length < info.Length) throw new ArgumentException("Save buffer too small.", nameof(destination));
        int fd;
        fixed (byte* path = Encoding.UTF8.GetBytes($"savedata0:/wind{id}.bin\0"))
            fd = sceIoOpen(path, (int)SceIoMode.SCE_O_RDONLY, 0);
        Check(fd, "open");
        try
        {
            fixed (byte* data = destination)
            {
                int offset = 0;
                while (offset < info.Length)
                {
                    int count = sceIoRead(fd, data + offset, (uint)(info.Length - offset));
                    Check(count, "read");
                    if (count == 0) throw new EndOfStreamException("Truncated Vita save.");
                    offset += count;
                }
                return offset;
            }
        }
        finally { sceIoClose(fd); }
    }

    private static void Put(string value, Span<ushort> field)
    {
        string text = TextInputState.TruncateUtf16((value ?? "").Replace('\0', ' '), field.Length - 1);
        for (int i = 0; i < text.Length; i++) field[i] = text[i];
    }

    private static string Text(ReadOnlySpan<ushort> field)
    {
        int end = field.IndexOf((ushort)0);
        fixed (ushort* p = field) return new string((char*)p, 0, end < 0 ? field.Length : end);
    }

    private static void Check(int rc, string operation)
    {
        if (rc < 0) throw new IOException($"Vita save {operation} failed (0x{rc:x8}).");
    }
}
