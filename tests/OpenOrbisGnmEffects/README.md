# GNM WindFX pixel test

This optional test takes the original, trusted five-technique sprite fixture used by the two-player replay. The fixture is external. The test reads its technique and parameter names from reflection. The five graphics techniques must cover premultiplied whitening, a two-half atlas maximum, threshold counting, coverage, and clamped presentation, in that order.

Activate the OpenOrbis workload in PowerShell 7.3+, then run from the engine root.

```powershell
$fx = (Resolve-Path ./path/to/fixture.windfx).Path
$out = Join-Path $PWD ("artifacts/gnm-effects-" + [guid]::NewGuid())
dotnet publish ./tests/OpenOrbisGnmEffects -c Release -p:OpenOrbisFormat=Eboot "-p:WindGnmFixture=$fx" -o "$out/app"
if ($LASTEXITCODE) { throw "Publish failed" }
& "$env:OPENORBIS_SDK/run-shadps4.ps1" -Eboot "$out/app/eboot.bin" -Output "$out/run" -Readback -Expect 'GNMFX PASS'
```

The project converts the supplied WindFX to GFX7 under `obj`. It tests five graphics programs, changes several uniforms within one frame, selects a named texture, switches two render targets and reads back 13 pixels. Each channel permits at most one unit of rounding. The recorded shadPS4 run matched all expected bytes exactly. It also waited for a VideoOut flip. No hardware test was performed.

The compiler cache can be selected via `-p:WindGnmCompilerCache=C:\cache\gnm`. See the driver README for the supported shader profile and the two pinned host archives.

To test the published driver, add `-p:WindGnmPackageVersion=<local-version>`, omit `-p:OpenOrbisFormat=Eboot` and pass `"$out/app/OpenOrbisGnmEffects.pkg"` to the runner. The [regression log](evidence/regression/guest.txt) records the sampled colors. The [runner result](evidence/regression/result.json) includes the package hash, guest status and emulator revision.
