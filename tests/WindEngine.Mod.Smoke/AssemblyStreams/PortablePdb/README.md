# Portable PDBs for mod assemblies

A mod session retains the first accepted image and its matching portable symbols. Wind validates the PDB content ID against the PE's portable CodeView GUID and stamp. A stack trace requesting file information resolves the last visible sequence point at or before the guest IL offset. A missing, damaged or mismatched PDB leaves the filename empty and the line and column at zero. The session owns the symbol metadata and counts retained symbol bytes toward its assembly-stream limit.

The six test modes use the same guest and streamed image on desktop .NET 10, upstream LeanCLR with CoreLib 10.0.8 and Wind. They check two positions in the same method, an exception's throw site, and a stack frame that omitted file information. All three keep the first load's symbol state on duplicate loads. The deliberate mismatch uses another assembly's PDB with shifted source lines. The reference runtimes returned those shifted positions on the observed Windows x64 build. Wind rejected the mismatched ID. [Recorded positions](observations.json)

For an ordinary `ModPackage`, supply the matching `.pdb` under the same package directory and file stem as its DLL. The same rule applies to a game-provided library. `Package` exercises a normally referenced dependency on desktop CLR, upstream LeanCLR and Wind. Giving Wind both files yields the three source positions from the streamed comparison. Tests also place a valid PDB beside the host file while omitting it from the mod package, pass it under an unrelated name, and supply a damaged or mismatched PDB under the expected name. Each of these package configurations returns zero line and column for the dependency. The regular package cases entered the source after the fourth native release.

Run from the repository root after preparing the pinned LeanCLR executable and CoreLib. The script checks the current source positions against the other two runtimes and writes per-process logs. [CLI preparation](../../CoreClrOracle/README.md)

```powershell
./tests/WindEngine.Mod.Smoke/AssemblyStreams/PortablePdb/verify.ps1 -OutputDirectory artifacts/assembly-symbols-replay
```
