using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Metal;

// objc_msgSend is not variadic on arm64. Use fixed signatures, including HFA and large struct returns.
internal static unsafe class ObjC
{
    private const string Runtime = "/usr/lib/libobjc.A.dylib";
    private static readonly ConcurrentDictionary<string, nint> selectors = new(StringComparer.Ordinal);

    [DllImport(Runtime)] private static extern nint sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Runtime)] private static extern nint objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Runtime)] internal static extern nint objc_retain(nint obj);
    [DllImport(Runtime)] internal static extern void objc_release(nint obj);
    [DllImport("/usr/lib/libSystem.B.dylib")] private static extern int pthread_main_np();
    internal static bool IsMainThread => pthread_main_np() != 0;

    internal static nint Sel(string name) => selectors.GetOrAdd(name, static s => sel_registerName(s));
    internal static bool Has(nint obj, string name) => Bool(obj, Sel("respondsToSelector:"), Sel(name)) != 0;
    internal static nint New(string name) => Require(Send(objc_getClass(name), Sel("new")), name);
    internal static nint Require(nint obj, string name) => obj != 0 ? obj : throw new InvalidOperationException($"Metal could not create {name}.");

    // Integer and pointer arguments occupy one native register. BOOL, double and structs use their own signatures.
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern nint Send(nint obj, nint sel);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern nint Send(nint obj, nint sel, nint a);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern nint Send(nint obj, nint sel, nint a, nint b);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern nint Send(nint obj, nint sel, nint a, nint b, nint c);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern void Call(nint obj, nint sel, nint a, nint b, nint c, nint d, nint e, nint f);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern byte Bool(nint obj, nint sel);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern byte Bool(nint obj, nint sel, nint a);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern byte Bool(nint obj, nint sel, ulong a, ulong b);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern void SetBool(nint obj, nint sel, byte value);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern void SetDouble(nint obj, nint sel, double value);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern void SetColor(nint obj, nint sel, MTLClearColor value);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern void SetViewport(nint obj, nint sel, MTLViewport value);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern void SetScissor(nint obj, nint sel, MTLScissorRect value);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern void Replace(nint obj, nint sel, MTLRegion region, nuint mip, nint data, nuint pitch);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern void Dispatch(nint obj, nint sel, MTLSize count, MTLSize threads);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern void CopyToTexture(nint obj, nint sel, nint src, nuint offset, nuint pitch,
        nuint bytes, MTLSize size, nint dst, nuint slice, nuint level, MTLOrigin origin);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern void CopyToBuffer(nint obj, nint sel, nint src, nuint slice, nuint level,
        MTLOrigin origin, MTLSize size, nint dst, nuint offset, nuint pitch, nuint bytes);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] internal static extern void CopyBuffer(nint obj, nint sel, nint src, nuint offset, nint dst, nuint start, nuint bytes);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern MTLSize GetSize(nint obj, nint sel);
    [DllImport(Runtime, EntryPoint = "objc_msgSend_stret")] private static extern void GetSizeX64(out MTLSize result, nint obj, nint sel);

    internal static MTLSize Size(nint obj, string property)
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return GetSize(obj, Sel(property));
        GetSizeX64(out var result, obj, Sel(property));
        return result;
    }

    internal static nint String(string text)
    {
        fixed (char* ptr = text)
            return Send(objc_getClass("NSString"), Sel("stringWithCharacters:length:"), (nint)ptr, text.Length);
    }

    internal static NSError? Error(nint obj) => obj == 0 ? null :
        new(Marshal.PtrToStringUTF8(Send(Send(obj, Sel("localizedDescription")), Sel("UTF8String"))));
}

internal sealed record NSError(string? LocalizedDescription);

// All wrappers own a +1 reference. Borrowed results from getters are retained at the boundary.
// Descriptors' child views are borrowed and used only within their owner's using scope.
internal abstract class MetalObject(nint handle) : IDisposable
{
    private nint handle = ObjC.Require(handle, "native object");
    internal nint Handle => handle;
    protected nint Get(string property) => ObjC.Send(handle, ObjC.Sel(property));
    protected void Set(string selector, nint value) => ObjC.Send(handle, ObjC.Sel(selector), value);
    protected void Set(string selector, bool value) => ObjC.SetBool(handle, ObjC.Sel(selector), value ? (byte)1 : (byte)0);
    public virtual void Dispose()
    {
        nint obj = Interlocked.Exchange(ref handle, 0);
        if (obj != 0) ObjC.objc_release(obj);
    }
}
