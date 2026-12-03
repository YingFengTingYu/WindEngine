param([string]$OutputDirectory, [string]$WindowsDesktopDirectory)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$archives = Join-Path $repo 'artifacts/coreclr-contracts/archives'
$source = Join-Path $archives 'leanclr-9a8ce810b75da72cc0c0e55c2c21480f9287c64c'
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/coreclr-contracts/explicit-layout-guards' }
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$il = Join-Path $source 'src/tests/runtime-regressions/InvalidLayouts.il'
if ((Get-FileHash $il).Hash -ne '344A7882DF24079F6BE903340E07E44DF971F94AA13465BCB266250492CB75C4') { throw 'Unexpected upstream layout source.' }
$fixture = Join-Path $output 'InvalidLayouts.dll'
& (Join-Path $env:windir 'Microsoft.NET/Framework64/v4.0.30319/ilasm.exe') /quiet /dll "/output:$fixture" $il
if ($LASTEXITCODE) { throw 'Assembling the upstream guest failed.' }
$sdk = Join-Path $output 'sdk'
dotnet build (Join-Path $PSScriptRoot 'ExplicitLayouts.csproj') "-p:InvalidLayoutsDll=$fixture" --artifacts-path $sdk -c Release -m:1 --nologo -v:q
if ($LASTEXITCODE) { throw 'Building the metadata observation failed.' }
dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') --artifacts-path $sdk -c Release -m:1 --nologo -v:q
if ($LASTEXITCODE) { throw 'Building the Wind runner failed.' }
$guest = Join-Path $sdk 'bin/ExplicitLayouts/release/ExplicitLayouts.dll'
$cli = Join-Path $archives 'coreclr-runner/bin/leanrun.exe'
$bcl = Join-Path $source 'out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0'
# The unmodified IL fixture references mscorlib; its .NET 10 facade forwards legacy CAS types.
if (!$WindowsDesktopDirectory) { $WindowsDesktopDirectory = Join-Path $env:ProgramFiles 'dotnet/shared/Microsoft.WindowsDesktop.App/10.0.15' }
if (!(Test-Path (Join-Path $WindowsDesktopDirectory 'System.Security.Permissions.dll'))) { throw 'The legacy mscorlib facade needs the WindowsDesktop .NET 10 assembly set.' }
dotnet $guest *> (Join-Path $output 'desktop.log')
if ($LASTEXITCODE) { throw "Desktop run failed. See $output." }
& $cli -l (Split-Path $guest) -l $bcl -l $WindowsDesktopDirectory -e 'Observation::Run' ExplicitLayouts *> (Join-Path $output 'upstream.log')
if ($LASTEXITCODE) { throw "LeanCLR run failed. See $output." }
dotnet (Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll') $guest Observation Run default $fixture *> (Join-Path $output 'wind.log')
if ($LASTEXITCODE) { throw "Wind run failed. See $output." }
$desktop = Get-Content (Join-Path $output 'desktop.log')
$wind = Get-Content (Join-Path $output 'wind.log')
$upstream = Get-Content (Join-Path $output 'upstream.log')
if ($desktop.Count -ne 13 -or ($wind -join "`n") -cne ($desktop -join "`n") -or ($upstream -join "`n") -cne ((@($desktop) + 'ok!') -join "`n")) { throw "Layout observations differ. See $output." }
dotnet (Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll') $guest Observation CheckOffsetInWind default $fixture *> (Join-Path $output 'wind-offset.log')
$offset = @(Get-Content (Join-Path $output 'wind-offset.log'))
if ($LASTEXITCODE -or $offset.Count -ne 2 -or $offset[0] -cne 'BadOffsetOverflow TypeLoadException' -or $offset[1] -cne $offset[0]) { throw "Unexpected Wind offset result. See $output." }
[ordered]@{upstreamSourceSha256=(Get-FileHash $il).Hash; fixtureSha256=(Get-FileHash $fixture).Hash; guestSha256=(Get-FileHash $guest).Hash;
    cliSha256=(Get-FileHash $cli).Hash; permissionsSha256=(Get-FileHash (Join-Path $WindowsDesktopDirectory 'System.Security.Permissions.dll')).Hash;
    desktop=$desktop; upstream=$upstream; wind=$wind; windOffset=$offset} |
    ConvertTo-Json | Set-Content (Join-Path $output 'observations.json') -Encoding utf8
$wind
