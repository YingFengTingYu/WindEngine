param([Parameter(Mandatory)][string]$Destination, [string]$Version, [switch]$VerifyManaged)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$work = Join-Path $repo "artifacts/leanclr-conformance/native-mono/$PID"
$source = Join-Path $work 'inputs'
& (Join-Path $PSScriptRoot 'verify.ps1') -PrepareOnly -Suite CoreTests,CorlibTests,GcTests -OutputDirectory $source
$runner = Join-Path $work 'runner'
$build = @('build', (Join-Path $PSScriptRoot 'OfficialCli/OfficialCli.csproj'), '-c', 'Release', '-v:q',
    '--artifacts-path', (Join-Path $work 'sdk'), '-o', $runner)
if ($Version) { $build += "-p:Version=$Version" }
dotnet @build
if ($LASTEXITCODE) { throw 'Could not build the external test adapter writer.' }
$tool = Join-Path $runner 'OfficialCli.dll'
dotnet $tool --stage-mono $source (Join-Path $PSScriptRoot 'OfficialCli/native-mono-cases.txt') $Destination
if ($LASTEXITCODE) { throw 'Could not stage the external Mono contracts.' }
if ($VerifyManaged) {
    dotnet $tool --run-mono $Destination
    if ($LASTEXITCODE) { throw 'Managed Mono contract replay failed.' }
}
