[CmdletBinding()]
param([string] $OutputDirectory, [string] $ModPackageVersion)

$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../../..'))
if (!$OutputDirectory) {
    $OutputDirectory = Join-Path $repository 'artifacts/mod-target-frameworks/runtime-async-contracts'
}
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$guestBuild = Join-Path $output 'guest'
$runnerBuild = Join-Path $output 'runner'
$replay = [IO.Directory]::CreateDirectory((Join-Path $output 'replay')).FullName

dotnet build (Join-Path $PSScriptRoot 'Guest/RuntimeAsyncGuest.csproj') -c Release --artifacts-path $guestBuild --nologo -v:q "-p:ModPackageVersion=$ModPackageVersion"
if ($LASTEXITCODE -ne 0) { throw 'Building the .NET 11 guest failed.' }
$dll = Join-Path $guestBuild 'bin/RuntimeAsyncGuest/release/RuntimeAsyncGuest.dll'
$sha256 = (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash
dotnet $dll | Tee-Object -FilePath (Join-Path $replay 'clr.log')
if ($LASTEXITCODE -ne 0) { throw 'The desktop CLR 11 oracle failed.' }
Copy-Item -LiteralPath $dll -Destination $replay
$sha256 | Set-Content -LiteralPath (Join-Path $replay 'guest.sha256')

dotnet build (Join-Path $PSScriptRoot 'Runner/RuntimeAsyncRunner.csproj') -c Release --artifacts-path $runnerBuild --nologo -v:q "-p:ModPackageVersion=$ModPackageVersion"
if ($LASTEXITCODE -ne 0) { throw 'Building the .NET 10 interpreter runner failed.' }
$runner = Join-Path $runnerBuild 'bin/RuntimeAsyncRunner/release/RuntimeAsyncRunner.dll'
dotnet $runner $replay | Tee-Object -FilePath (Join-Path $output 'interpreter.log')
if ($LASTEXITCODE -ne 0) { throw 'The .NET 10 interpreter did not match the CLR 11 observations.' }
