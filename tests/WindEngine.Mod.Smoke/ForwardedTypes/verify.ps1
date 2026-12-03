param([string]$OutputDirectory, [string]$Runner)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/forwarded-types' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$flags = @('--artifacts-path', $sdk, '-c', 'Release', '-m:1', '--nologo', '-v:q')
dotnet build (Join-Path $PSScriptRoot 'Fixture/Fixture.csproj') @flags
if ($LASTEXITCODE) { throw 'Forwarded-types fixture build failed.' }
dotnet build (Join-Path $PSScriptRoot 'Guest/ForwardedTypesGuest.csproj') @flags
if ($LASTEXITCODE) { throw 'Forwarded-types guest build failed.' }
if (!$Runner) {
    dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') @flags
    if ($LASTEXITCODE) { throw 'Interpreter build failed.' }
    $Runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
}
$Runner = [IO.Path]::GetFullPath($Runner)

$fixture = Join-Path $out 'images'
dotnet (Join-Path $sdk 'bin/Fixture/release/Fixture.dll') $fixture
if ($LASTEXITCODE) { throw 'Could not generate the facade test images.' }
$guest = Join-Path $sdk 'bin/ForwardedTypesGuest/release/ForwardedTypesGuest.dll'
$dlls = @('ForwardedBridge.dll','ForwardedFacade.dll','ForwardedImplementation.dll' | ForEach-Object { Join-Path $fixture $_ })
$resources = @('ForwardedPartial.bin','ForwardedNestedTarget.bin','ForwardedNestedFacade.bin')
$resourceArgs = @($resources | ForEach-Object { '--resource'; $_ })
$cases = [ordered]@{}
Push-Location $fixture
try {
    foreach ($case in 'NoForwarders','Package','Framework','PartialFailures','NestedLoadFailure') {
        $expected = @(dotnet --fx-version 10.0.15 $guest $case $fixture)
        if ($LASTEXITCODE -or !$expected.Count) { throw "Incomplete CLR observation for $case." }
        $expected | Set-Content -Encoding utf8 (Join-Path $out "$case.clr.log")
        $actual = @(dotnet $Runner $guest Program $case streams @dlls @resourceArgs 2> (Join-Path $out "$case.stderr.log"))
        $exitCode = $LASTEXITCODE
        $actual | Set-Content -Encoding utf8 (Join-Path $out "$case.wind.log")
        $cases[$case] = [ordered]@{
            matched = $exitCode -eq 0 -and ($expected -join "`n") -ceq ($actual -join "`n")
            lines = $expected.Count
            exitCode = $exitCode
        }
    }
} finally { Pop-Location }
[ordered]@{
    guestSha256 = (Get-FileHash $guest).Hash
    backendSha256 = (Get-FileHash (Join-Path (Split-Path $Runner) 'WindEngine.Mod.DotNet.dll')).Hash
    images = @(Get-FileHash -LiteralPath ($dlls + @($resources | ForEach-Object { Join-Path $fixture $_ })) | Select-Object Path, Hash)
    cases = $cases
} | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $out 'comparison.json')
$failed = @($cases.Keys | Where-Object { !$cases[$_].matched })
if ($failed.Count) { throw "CLR differences in $($failed -join ', '). See $out." }
Write-Output "Matched all $($cases.Count) ForwardedTypes CLR cases."
