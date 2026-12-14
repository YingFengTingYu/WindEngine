#if NETSTANDARD2_1
namespace System.Runtime.CompilerServices;

// Keep init setter metadata local: a modern consumer may load modern Core
// with this portable platform assembly. Core's own shim is not present there.
internal static class IsExternalInit { }
#endif
