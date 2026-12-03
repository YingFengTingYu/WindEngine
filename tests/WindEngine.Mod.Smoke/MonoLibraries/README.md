# Mono 4.5 library differential

Run `./tests/WindEngine.Mod.Smoke/MonoLibraries/verify.ps1`. The script verifies SHA-256 hashes from the pinned LeanCLR distribution and compiles one guest against its Mono 4.5 assemblies. The desktop CLR executes the guest using its framework compatibility facades and the original Mono.Security.dll. The mod interpreter receives the same guest bytes plus unmodified System.dll, System.Core.dll, System.Numerics.dll, System.Xml.dll and Mono.Security.dll through the game's `WithLibraries` profile. [Pinned distribution](https://github.com/focus-creative-games/leanclr/tree/71e023be66f17e98f649c5316903b861a5f852bd/src/libraries/mono-4.5)

| Library | Exercised operations | Expected result |
| --- | --- | ---: |
| System.dll | BitVector32 boolean masks and bit sections | 263 |
| System.dll | NameValueCollection repeated keys, case-insensitive lookup and removal, value array | 1 |
| System.dll | UriBuilder setters, URI parsing and formatting with a nondefault port | 8443 |
| System.Core.dll | Enumerable.Range, Where, Select and Aggregate | 164 |
| System.Core.dll | Enumerable.Repeat, Concat, Select and Sum | 28 |
| System.Core.dll | HashSet growth, union, removal and lookup | 3 |
| System.Numerics.dll | BigInteger arithmetic across 32-bit limbs, signed DivRem, negative right shift, power and GCD | 54461 |
| System.Numerics.dll | BigInteger signed little-endian input and output, sign extension, independent arrays and empty input | 1304731317 |
| System.Numerics.dll | Complex multiplication, both division branches, conjugate, magnitude, polar construction and division by zero | 16321 |
| System.Xml.dll | In-memory game configuration with two namespaces, attributes sharing a local name, an empty element and entity-escaped text. The default reader rejects an external DTD. | 1738 |
| Mono.Security.dll | ASN.1 sequence construction, encoding, parsing and reading a child value | 906 |
| mscorlib.dll | Tuple factories of arity 1–8, long and derived tails, nullable elements, public ITuple indexing and formatting | 52 |
| mscorlib.dll | Tuple reference identity, copied guest structs, equality, ordering, selectors and trailing-eight hash behavior | 48795 |
| mscorlib.dll | Structural comparison of nested tuples and arrays, guest comparers that observe the tail, and a null element in the eighth position | 46225 |

The player package cannot provide System.dll. Removing the game-supplied System.dll makes the BitVector32 guest fail. The interpreter owns the core contracts, including mscorlib. The check exercises the listed synchronous paths. Other Mono members can require additional core operations or runtime services.

The three numeric cases also run in a separate desktop load context. It loads the distribution's `System.Numerics.dll` (SHA-256 `5F4E48523422201B261B30208C36E157FF7AF48FA2285682E10F39C92C3B5884`) and verifies that the guest's `typeof(BigInteger)` belongs to that exact assembly. Removing the numeric library from the VM profile must reject both a BigInteger case and a Complex case. The runner writes actual checksums and all guest, library and core-reference hashes to `artifacts/mono-libraries/results.json`.

The XML case also verifies that the reference reader comes from the original Mono System.Xml.dll (SHA-256 `47C40EA5CADB8490855A28890D09CC526F74880BE0A433FCEED20DCACD48E21F`). The game grants `WithSystemInformation()` for Mono's time-seeded name table and `WithPackageFileSystem()` for the verifier to accept the path normalization call in Mono's resolver. This grants access to virtual package and temporary files. The document is read from a string with a null resolver, DTD processing prohibited, and a 4096-character limit. A separate default-reader invocation rejects an external DTD identifier with `XmlException` before resolution. The XML case uses a 10-million-instruction, 15-second budget. Its first use exceeded the one-million-instruction default.

The three `System.Tuple` cases run on the default mod backend. Its core contracts implement these members directly. The fixture ships its ordinary Mono.Security dependency in the mod package. The tests also cover a derived tuple that reimplements public `ITuple`, invalid tail types, out-of-range indices, and the value returned by a user-defined struct's virtual `ToString()`.

When the locally built official `leanrun` is available at `artifacts/leanclr-conformance/official-cli/build/bin/leanrun.exe`, the script runs the same guest DLL with the distribution's libraries and compares the three numeric checksums, the XML result and the three tuple results. Pass `-Leanrun <path>` to select another build. A successful comparison writes the CLI executable hash, guest hash and verified values to `leanrun-results.json` in the output directory.
