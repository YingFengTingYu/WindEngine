param([string]$OutputDirectory, [string]$Runner, [string]$X86Dotnet, [switch]$CompareLeanClr, [switch]$StagePlayer)

$ErrorActionPreference = 'Stop'
$tests = (Resolve-Path "$PSScriptRoot/../..").Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $tests '../../artifacts/mod-method-bodies' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$flags = @('--artifacts-path', "$out/sdk", '-c', 'Release', '--nologo', '-v:q')
dotnet build "$PSScriptRoot/MethodBodies.csproj" @flags
if ($LASTEXITCODE) { throw 'Building the method body fixture failed.' }
if (!$Runner) {
    dotnet build "$tests/CoreClrOracle/WindRunner.csproj" @flags
    if ($LASTEXITCODE) { throw 'Building the interpreter failed.' }
    $Runner = "$out/sdk/bin/WindRunner/release/WindRunner.dll"
}

$cases = 'IlSnapshot', 'LocalDescriptors', 'ClauseDescriptors', 'EmptyDescriptors', 'DescriptorArrays', 'BodyAvailability'
$suites = foreach ($framework in 'net10.0', 'net11.0') {
    $guest = "$out/sdk/bin/MethodBodies/release_$framework/MethodBodies.dll"
    $argsForComparison = @{
        Guest = $guest; GuestType = 'MethodBodies'; Runner = $Runner; Cases = $cases
    }
    & "$tests/CoreClrOracle/compare-guest.ps1" @argsForComparison -OutputDirectory "$out/$framework/desktop" `
        -CompareLeanClr:($CompareLeanClr -and $framework -eq 'net10.0') | Out-Host
    if ($X86Dotnet) {
        & "$tests/CoreClrOracle/compare-guest.ps1" @argsForComparison -OutputDirectory "$out/$framework/x86" -ClrHost $X86Dotnet | Out-Host
    }
    @{ Name = "MethodBodies-$framework"; Guest = $guest; Type = 'MethodBodies'; Framework = $framework; Selectors = $cases }
}
if ($StagePlayer) {
    & "$tests/MemoryViews/stage-player.ps1" -Runner $Runner -Suites $suites -OutputDirectory "$out/player"
}
