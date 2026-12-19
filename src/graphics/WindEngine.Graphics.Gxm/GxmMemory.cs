global using System;
global using System.Collections.Generic;
global using System.Runtime.InteropServices;
global using Vita;
global using static Vita.Native;
global using static WindEngine.Graphics.Gxm.GxmResult;

using System.Runtime.CompilerServices;

namespace WindEngine.Graphics.Gxm;

internal sealed class GxmException(int result, string call) : InvalidOperationException($"{call} failed (0x{result:x8})")
{
    internal SceGxmErrorCode Code => (SceGxmErrorCode)result;
}

internal static class GxmResult
{
    public static int Check(int result, [CallerArgumentExpression(nameof(result))] string call = "")
    {
        if (result < 0) throw new GxmException(result, call);
        return result;
    }
}

// GXM command buffers, USSE instructions and framebuffer memory have distinct
// mapping APIs. Keep each mapping paired with its kernel allocation.
internal sealed unsafe class GxmMemory : IDisposable
{
    internal enum Kind { Data, Texture, Display, VertexUsse, FragmentUsse }
    private const uint CdramPage = 256 * 1024;
    private const uint MainPage = 4096;
    private const int NoFreePhysicalPage = unchecked((int)0x80024302);
    private const int NoFreeCdramPage = unchecked((int)0x80024309);
    private int id = -1;
    private readonly Kind kind;
    internal void* Address { get; private set; }
    internal uint Offset { get; }
    internal bool InCdram { get; }
    internal uint Length { get; }

    private static uint Align(int bytes, uint page) => checked((uint)bytes + (page - 1)) & ~(page - 1);

    // Upper bound before choosing a heap. A fallback to main memory can use smaller pages.
    internal static uint TextureBudget(int bytes) => Align(bytes, bytes >= CdramPage ? CdramPage : MainPage);

    private static bool FitsCdram(uint length)
    {
        var free = new SceKernelFreeMemorySizeInfo { size = sizeof(SceKernelFreeMemorySizeInfo) };
        // An unavailable estimate must not prevent an otherwise valid allocation.
        return sceKernelGetFreeMemorySize(&free) < 0 || free.size_cdram >= length;
    }

    internal GxmMemory(int bytes, Kind kind = Kind.Data)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bytes);
        this.kind = kind;
        // Keep scanout in CDRAM. Query the current budget for large textures
        // only, since freeing an atlas can make the next one fit again.
        bool cdram = kind == Kind.Display ||
            (kind == Kind.Texture && bytes >= CdramPage && FitsCdram(Align(bytes, CdramPage)));
        Length = Align(bytes, cdram ? CdramPage : MainPage);
        uint type = (uint)(cdram ? SCE_KERNEL_MEMBLOCK_TYPE_USER_CDRAM_RW : SCE_KERNEL_MEMBLOCK_TYPE_USER_MAIN_NC_RW);
        fixed (byte* name = "Wind.Gxm\0"u8)
        {
            id = sceKernelAllocMemBlock(name, type, Length, null);
            // The free total cannot guarantee contiguous pages or exclude a
            // concurrent allocation. Only retry actual page exhaustion.
            if (cdram && kind == Kind.Texture && id is NoFreePhysicalPage or NoFreeCdramPage)
            {
                cdram = false;
                Length = Align(bytes, MainPage);
                id = sceKernelAllocMemBlock(name, (uint)SCE_KERNEL_MEMBLOCK_TYPE_USER_MAIN_NC_RW, Length, null);
            }
            if (id < 0)
            {
                var free = new SceKernelFreeMemorySizeInfo { size = sizeof(SceKernelFreeMemorySizeInfo) };
                sceKernelGetFreeMemorySize(&free);
                throw new OutOfMemoryException($"GXM {kind} {Length} bytes failed (0x{id:x8}), free main {free.size_user}, CDRAM {free.size_cdram}");
            }
        }
        try
        {
            void* address;
            Check(sceKernelGetMemBlockBase(id, &address));
            uint offset = 0;
            if (kind == Kind.VertexUsse) Check(sceGxmMapVertexUsseMemory(address, Length, &offset));
            else if (kind == Kind.FragmentUsse) Check(sceGxmMapFragmentUsseMemory(address, Length, &offset));
            else Check(sceGxmMapMemory(address, Length, SceGxmMemoryAttribFlags.SCE_GXM_MEMORY_ATTRIB_RW));
            InCdram = cdram;
            Address = address;
            Offset = offset;
        }
        catch { sceKernelFreeMemBlock(id); throw; }
    }

    public void Dispose()
    {
        if (id < 0) return;
        if (kind == Kind.VertexUsse) sceGxmUnmapVertexUsseMemory(Address);
        else if (kind == Kind.FragmentUsse) sceGxmUnmapFragmentUsseMemory(Address);
        else sceGxmUnmapMemory(Address);
        sceKernelFreeMemBlock(id);
        id = -1;
        Address = null;
    }
}
