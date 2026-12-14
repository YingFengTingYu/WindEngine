# WindEngine runtime libraries on classic Mono

WindEngine Core and WindEngine.Graphics.OpenGL offer netstandard2.1 alongside
net8.0 and net10.0. This is a library target, not a new OS host. The application
still owns window/context creation, the event loop and its native GL resolver.

Build with the repository's normal SDK. For a classic Mono deployment, stage
the managed dependencies in the application directory:

    python3 tools/stage-classic-mono.py path/to/app

Add `--include-portable-libraries` for Spine, Cocos particles, Models, Tracker
and Mod with the Lua and JavaScript backends. This does not stage platform hosts
or build-time tools. For classic Mono only, JavaScript stages the official
netstandard2.0 assets of Jint and Acornima without changing their versions.
Tracker keeps the SIMD paths on modern targets and uses its scalar paths
on netstandard2.1.

Use the ordinary NuGet assets on modern .NET. For classic Mono the staging
tool selects Markdig's official netstandard2.0 asset at the same version.
It also stages the JSON package's netstandard2.0 dependency graph, including
the managed async interfaces and Tasks.Extensions used by that JSON assembly.
The ordinary Markdig 2.1 binary can fail on classic Mono builds whose mscorlib
lacks the readonly return custom modifier on ReadOnlySpan<T>. WindEngine
itself avoids that metadata mismatch for span indexing and pinning; it still
uses spans and retains their bounds and lifetime constraints.

The 2.1 GL bindings choose Windows Stdcall or non-Windows Cdecl when
binding the imported address. There is one portable DLL and no bundled native
library. Modern .NET retains its direct function pointers. Classic Mono
JIT smoke coverage does not establish AOT, every platform port, every CPU
architecture, or a particular OS package's runtime support.
