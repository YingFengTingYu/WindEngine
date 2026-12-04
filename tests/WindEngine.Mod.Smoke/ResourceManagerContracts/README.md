# Assembly-backed ResourceManager strings

Run from the repository root with PowerShell 7.4 or later and the .NET 10 desktop runtime and targeting pack.

```powershell
pwsh -NoProfile -File tests/WindEngine.Mod.Smoke/ResourceManagerContracts/verify.ps1
```

The VB fixture uses a strong-typed resource accessor and SDK-built `.resx` resources for `fr`, `fr-CA`, and the default set. The C# fixture checks a neutral culture whose default set is in a satellite, a manifest-name case mismatch, constructor and key argument checks, missing resources, and non-string resource entries. Both fixtures run as desktop CLR applications and as WindEngine guests. The isolation checks move the same satellite images to a different package or directory and compare with a desktop configuration that lacks those satellites.

The binding covers standard version 2 binary resource sets, the assembly and type constructors, both `GetString` overloads, `BaseName`, `IgnoreCase`, and `ReleaseAllResources`. The three-argument assembly constructor accepts a null resource-set type. The reader consumes built-in string and null values directly from bounded resource data. Lookup probes satellites by the main assembly's package, directory, culture, identity, and version. The fixture also checks `AppDomain.Load` with the full satellite identity, enumeration and resource stream access, with both a single culture and two coexisting cultures.

Logs are stored in `artifacts/mod-resource-manager/verification`. The lookup order and exception cases follow the [.NET resource lookup reference](https://learn.microsoft.com/en-us/dotnet/fundamentals/runtime-libraries/system-resources-resourcemanager-getstring).

## Stage the same DLLs for published players

```powershell
$test = 'tests/WindEngine.Mod.Smoke/ResourceManagerContracts'
$out = 'artifacts/mod-resource-manager'
dotnet build tests/WindEngine.Mod.Smoke/CoreClrOracle/WindRunner.csproj -c Release --artifacts-path "$out/runner"
& "$test/stage-player.ps1" -WindRunner "$out/runner/bin/WindRunner/release/WindRunner.dll" `
    -VerificationDirectory "$out/verification" -OutputDirectory "$out/player"
```

`invariant.tsv` carries both physical satellites with distinct directory keys and runs the invariant string selector against an invariant desktop reference. Use it for the default Bootsharp browser player. `cases.tsv` also carries the localized and exception selectors for players with named cultures. `reflection.tsv` exercises explicit named satellite assembly access.
