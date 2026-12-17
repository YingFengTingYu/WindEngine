using WindEngine.App;

namespace WindEngine.Platforms.Vita.Homebrew;

public enum VitaCameraFacing { Front, Back }

/// <summary>Application-thread capture. Dispose when finished. Losing focus closes the camera.</summary>
public sealed unsafe class VitaCamera : IDisposable
{
    public const int Width = 320, Height = 240;
    public const int LumaBytes = Width * Height, ChromaBytes = LumaBytes / 4;
    public const int FrameBytes = LumaBytes + 2 * ChromaBytes;
    private readonly AppLoop loop;
    private readonly int device;
    private int block = -1;
    private byte* pixels;
    private bool opened, started;

    public bool IsClosed => block < 0;
    public ulong FrameNumber { get; private set; }
    public ulong Timestamp { get; private set; }

    internal VitaCamera(AppLoop loop, VitaCameraFacing facing)
    {
        this.loop = loop;
        device = facing switch
        {
            VitaCameraFacing.Front => (int)SceCameraDevice.SCE_CAMERA_DEVICE_FRONT,
            VitaCameraFacing.Back => (int)SceCameraDevice.SCE_CAMERA_DEVICE_BACK,
            _ => throw new ArgumentOutOfRangeException(nameof(facing))
        };
        try
        {
            // Camera DMA needs a physically contiguous, uncached main-memory block.
            fixed (byte* name = "WindCamera\0"u8)
                block = sceKernelAllocMemBlock(name, SCE_KERNEL_MEMBLOCK_TYPE_USER_MAIN_PHYCONT_NC_RW, 2 * 1024 * 1024, null);
            Check(block, "allocate");
            void* address = null;
            Check(sceKernelGetMemBlockBase(block, &address), "map");
            if (address == null) throw new IOException("Missing camera buffer.");
            pixels = (byte*)address;
            var info = Describe(pixels);
            Check(sceCameraOpen(device, &info), "open");
            opened = true;
            Check(sceCameraStart(device), "start");
            started = true;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal static SceCameraInfo Describe(byte* data) => new()
    {
        size = (uint)sizeof(SceCameraInfo),
        priority = (ushort)SceCameraPriority.SCE_CAMERA_PRIORITY_SHARE,
        format = (ushort)SceCameraFormat.SCE_CAMERA_FORMAT_YUV420_PLANE,
        resolution = (ushort)SceCameraResolution.SCE_CAMERA_RESOLUTION_320_240,
        framerate = (ushort)SceCameraFrameRate.SCE_CAMERA_FRAMERATE_30_FPS,
        range = 1,
        sizeIBase = LumaBytes, sizeUBase = ChromaBytes, sizeVBase = ChromaBytes,
        pIBase = data, pUBase = data + LumaBytes, pVBase = data + LumaBytes + ChromaBytes
    };

    /// <summary>Poll for a new I420 frame. Output is tightly packed Y, U, V planes. No allocation or wait.</summary>
    public bool TryRead(Span<byte> destination)
    {
        loop.VerifyAccess();
        ObjectDisposedException.ThrowIf(IsClosed, this);
        if (destination.Length < FrameBytes) throw new ArgumentException("Buffer is too small.", nameof(destination));
        SceCameraRead read = new() { size = (uint)sizeof(SceCameraRead), mode = 1 };
        int rc = sceCameraRead(device, &read);
        if ((uint)rc is (uint)SceCameraErrorCode.SCE_CAMERA_ERROR_ALREADY_READ or
            (uint)SceCameraErrorCode.SCE_CAMERA_ERROR_TIMEOUT or (uint)SceCameraErrorCode.SCE_CAMERA_ERROR_NOT_ACTIVE)
            return false;
        Check(rc, "read");
        if (read.frame == FrameNumber && read.timestamp == Timestamp) return false;
        new ReadOnlySpan<byte>(pixels, FrameBytes).CopyTo(destination);
        FrameNumber = read.frame;
        Timestamp = read.timestamp;
        return true;
    }

    private static void Check(int rc, string operation)
    {
        if (rc < 0) throw new IOException($"Vita camera {operation} failed (0x{rc:x8}).");
    }

    public void Dispose()
    {
        if (IsClosed) return;
        loop.VerifyAccess();
        if (started) sceCameraStop(device);
        started = false;
        if (opened) Check(sceCameraClose(device), "close");
        opened = false;
        Check(sceKernelFreeMemBlock(block), "free");
        block = -1;
        pixels = null;
    }
}
