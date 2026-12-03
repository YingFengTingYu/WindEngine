# Framework reference tokens

The fixture uses original metadata rows in the pinned Windows x64 .NET 10.0.15 runtime pack. It checks `Module.ResolveType`, `ResolveMethod`, `ResolveField` and `ResolveMember`, plus the matching `ModuleHandle` APIs.

| Module | Original tokens | Coverage |
| --- | --- | --- |
| `System.Linq.dll` | `0x01000002`, `0x01000062` | ResourceManager and the forwarded nested List enumerator |
| `System.Net.Primitives.dll` | `0x01000002` | Same TypeRef row as Linq, different declaration |
| `System.Collections.dll` and `System.Linq.dll` | `0x1b000006` | Open KeyValuePair and a type-parameter signature, with repeated contexts |
| `System.Linq.dll` | `0x0a00002c`, `0x0a00065c` | Array.Empty method definition and String.Empty field |
| `System.Collections.dll` | `0x0a000115` | ValueTuple.Item1 with two different closed owners |
| `System.Linq.dll` | `0x2b000006`, `0x2b000027`, `0x2b000113` | Array.Empty with type and method substitutions, plus a MethodSpec whose parent is a local MethodDef |
| `System.Private.CoreLib.dll`, `Microsoft.VisualBasic.Core.dll`, `System.Private.Xml.dll` and `System.Text.Encoding.CodePages.dll` | 15 array MemberRefs | Synthetic array constructors and Get and Set methods, including method handles and reflection invocation |
| `System.Linq.dll`, `System.Console.dll` and `System.Private.CoreLib.dll` | Signature tokens | Original MethodDef, FieldDef, method and field MemberRef, StandAloneSig and TypeSpec bytes, rejected MethodSpec and malformed tokens, independent byte arrays |
| `System.Linq.dll`, `System.Console.dll`, `System.Private.Uri.dll` and `Microsoft.VisualBasic.Core.dll` | User-string offsets | An encoded empty string, Unicode code units, embedded NUL, compressed lengths, same offset in different modules and malformed offsets |
| `System.Diagnostics.FileVersionInfo.dll` | `0x0a000008` | File.Exists resolution and the default filesystem execution guard |

Run `./tests/WindEngine.Mod.Smoke/FrameworkTokenReferences/verify.ps1` in PowerShell 7 with desktop .NET 10.0.15. Pass `-LeanCli` and `-LeanBclDirectory` to also run the pinned LeanCLR interpreter with its .NET 10.0.8 BCL. Each runtime uses the same guest DLL. The array inventory selects the five Xml tokens by module version ID because they are five rows earlier in the LeanCLR pack. The remaining tested rows agree in both packs. The script saves the observations, execution statuses and image hashes under `artifacts/framework-token-references`. [Pinned LeanCLR CLI setup](../CoreClrOracle/README.md)

An open TypeSpec without generic arguments produced `ArgumentException` through Module and `BadImageFormatException` through ModuleHandle on desktop CLR and Wind. The pinned LeanCLR run returned successfully for those two calls.

Array Get, Set and constructor descriptors resolved on all three runtimes. Desktop CLR and Wind reported `0x06000000` for synthetic method metadata tokens. LeanCLR reported zero. Reflective Get and Set gave the same results in all three runtimes. The constructor invoked with dimensions 2 and 3 created a six-element array on desktop CLR, managed Wind and Windows x64 NativeAOT Wind. Repeated runs of the same pinned LeanCLR CLI and BCL produced both a zero-length array and an `OverflowException` wrapped in `TargetInvocationException`. The receipt records the observed LeanCLR result in `leanArrayConstructor`. Wind is checked against the desktop CLR on every run.

The array inventory compares runtime handles after the round trip through `GetMethodFromHandle`. In the mixed inventory, desktop CLR returned distinct reflection objects for two `string[,]` members from `Microsoft.VisualBasic.Core.dll`. Their runtime handles agreed. Wind and LeanCLR also compared the recovered reflection descriptors equal.

Inside the Linq user-string heap, offset `0x184` starts a payload with an even encoded byte length. Desktop CLR and Wind return 55 UTF-16 code units. LeanCLR rejects the offset as out of range. The final padding byte at offset `0x323` returns an empty string on LeanCLR and raises `ArgumentException` on desktop CLR and Wind. All three runtimes reject the truncated payload at offset `0x31e` as out of range.

To reuse a published Windows NativeAOT game built with `IncludeDelegateReplay=true`, pass its executable to `verify.ps1 -NativePlayer`. The script stages the same fixture and one adapter per case. It checks the native PE header and compares the player's output with all 105 desktop observations. The receipt includes the player SHA-256. Pass `-Runner` to select a managed runner built against the same SDK package.

For the Windows x86 .NET 10.0.15 reference process, pass `-ClrHost "${env:ProgramFiles(x86)}/dotnet/dotnet.exe"`. The same fixture selects the two CoreLib array rows by module version ID. The x86 CLR uses `0x0a001095` and `0x0a001096` for Get and the constructor. Both Wind players use `0x0a001096` and `0x0a001097` from the SDK's x64 catalog.
