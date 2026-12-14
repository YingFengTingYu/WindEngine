using ZstdSharp;
#if NETSTANDARD2_1
using System.Runtime.InteropServices;
using ZstdSharp.Unsafe;
#endif

namespace WindEngine.Compatibility;

/// <summary>Reuses a Zstd context without relying on the classic Mono readonly-span pinning signature.</summary>
internal sealed class AssetZstdDecoder : IDisposable
{
#if NETSTANDARD2_1
    private sealed unsafe class Context : SafeHandle
    {
        public Context() : base(IntPtr.Zero, ownsHandle: true)
        {
            SetHandle((IntPtr)Methods.ZSTD_createDCtx());
            if (IsInvalid) throw new OutOfMemoryException();
        }
        public override bool IsInvalid => handle == IntPtr.Zero;
        protected override bool ReleaseHandle()
        {
            Methods.ZSTD_freeDCtx((ZSTD_DCtx_s*)handle);
            return true;
        }
    }

    private readonly Context context = new();

    public unsafe int Unwrap(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        bool acquired = false;
        try
        {
            context.DangerousAddRef(ref acquired);
            fixed (byte* input = &BclCompat.PinReadOnly(source))
            fixed (byte* output = destination)
                return checked((int)Methods.ZSTD_decompressDCtx((ZSTD_DCtx_s*)context.DangerousGetHandle(),
                    output, (nuint)destination.Length, input, (nuint)source.Length).EnsureZstdSuccess());
        }
        finally
        {
            if (acquired) context.DangerousRelease();
        }
    }

    public unsafe Span<byte> Unwrap(ReadOnlySpan<byte> source, int maxDecodedSize)
    {
        ulong length;
        fixed (byte* input = &BclCompat.PinReadOnly(source))
            length = Methods.ZSTD_getFrameContentSize(input, (nuint)source.Length);
        if (length >= ulong.MaxValue - 1 || maxDecodedSize < 0 || length > (ulong)maxDecodedSize)
            throw new InvalidDataException("Invalid or oversized Zstd frame.");
        var result = BclCompat.AllocateUninitializedArray<byte>((int)length);
        if (Unwrap(source, result) != result.Length)
            throw new InvalidDataException("Unexpected decoded Zstd frame length.");
        return result;
    }

    public void Dispose() => context.Dispose();
#else
    private readonly Decompressor context = new();
    public int Unwrap(ReadOnlySpan<byte> source, Span<byte> destination) => context.Unwrap(source, destination);
    public Span<byte> Unwrap(ReadOnlySpan<byte> source, int maxDecodedSize) => context.Unwrap(source, maxDecodedSize);
    public void Dispose() => context.Dispose();
#endif
}
