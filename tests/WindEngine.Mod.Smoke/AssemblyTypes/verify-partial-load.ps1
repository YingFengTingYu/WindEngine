param([string]$OutputDirectory, [string]$Runner)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/assembly-type-load-failures' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$files = Join-Path $out 'files'
$flags = @('-c', 'Release', '-m:1', '--nologo', '-v:q')
$fixture = Join-Path $PSScriptRoot 'Fixtures/Fixture/PartiallyLoadableRules.csproj'
dotnet build $fixture @flags --artifacts-path (Join-Path $out 'fixture-sdk') -o $files
if ($LASTEXITCODE) { throw 'Building the public failure fixture failed.' }
dotnet build $fixture @flags --artifacts-path (Join-Path $out 'private-sdk') -p:PrivateFailures=true -o $files
if ($LASTEXITCODE) { throw 'Building the private failure fixture failed.' }
dotnet build (Join-Path $PSScriptRoot 'AssemblyTypes.csproj') @flags --artifacts-path $sdk
if ($LASTEXITCODE) { throw 'Building the assembly discovery guest failed.' }
if (!$Runner) {
    dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') @flags --artifacts-path $sdk
    if ($LASTEXITCODE) { throw 'Building the Wind runner failed.' }
    $Runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
}
$runnerPath = (Resolve-Path -LiteralPath $Runner).Path
$guest = Join-Path $sdk 'bin/AssemblyTypes/release/AssemblyTypes.dll'
$resources = @('--resource', 'PartiallyLoadableRules.dll', '--resource', 'PrivateLoadFailures.dll', '--resource', 'TypeEnumerationDependency.dll')
$cases = 'PartialFailure', 'PrivateFailures', 'LoadDependency', 'FilterMissingDependency', 'FilterWithDependency'
Push-Location $files
try {
    foreach ($case in $cases) {
        $reference = @(dotnet --fx-version 10.0.15 $guest $case)
        if ($LASTEXITCODE -or !$reference.Count) { throw "Incomplete CLR reference for $case." }
        $reference | Set-Content -Encoding utf8 (Join-Path $out "$case.clr.log")
        $actual = @(dotnet $runnerPath $guest QuestPack.TypeLoadCases $case streams @resources 2> (Join-Path $out "$case.stderr.log"))
        $exitCode = $LASTEXITCODE
        $actual | Set-Content -Encoding utf8 (Join-Path $out "$case.wind.log")
        if ($exitCode -ne 0 -or ($actual -join "`n") -cne ($reference -join "`n")) {
            throw "CLR differences in $case. See $out."
        }
    }
} finally {
    Pop-Location
}
Write-Output "Matched all $($cases.Count) partial type-load cases."
