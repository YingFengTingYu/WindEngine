param([string]$OutputDirectory, [string]$Runner, [string]$ModPackageVersion, [switch]$FrameworkCatalog)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/assembly-type-enumeration' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$flags = @('--artifacts-path', $sdk, '-c', 'Release', '-m:1', '--nologo', '-v:q')
if ($ModPackageVersion) { $flags += "-p:ModPackageVersion=$ModPackageVersion" }
dotnet build (Join-Path $PSScriptRoot 'AssemblyTypes.csproj') @flags
if ($LASTEXITCODE) { throw 'Assembly discovery guest build failed.' }
if (!$Runner) {
    dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') @flags
    if ($LASTEXITCODE) { throw 'Interpreter build failed.' }
    $Runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
}
$guest = Join-Path $sdk 'bin/AssemblyTypes/release/AssemblyTypes.dll'
$cases = [ordered]@{}
foreach ($case in 'PackageOrder','FindRules','CoreTypes','LinqTypes','ForwardedTypes','ScopeAndIdentity') {
    $reference = @(dotnet --fx-version 10.0.15 $guest $case)
    if ($LASTEXITCODE -or !$reference.Count) { throw "Incomplete CLR reference for $case." }
    $reference | Set-Content -Encoding utf8 (Join-Path $out "$case.clr.log")
    $profile = if ($case -eq 'CoreTypes') { 'extended' } else { 'default' }
    $actual = @(dotnet $Runner $guest QuestPack.Discovery $case $profile 2> (Join-Path $out "$case.stderr.log"))
    $exitCode = $LASTEXITCODE
    $actual | Set-Content -Encoding utf8 (Join-Path $out "$case.wind.log")
    $cases[$case] = [ordered]@{ matched = $exitCode -eq 0 -and ($reference -join "`n") -ceq ($actual -join "`n")
        lines = $reference.Count; exitCode = $exitCode }
}
[ordered]@{ guestSha256 = (Get-FileHash $guest).Hash; backendSha256 = (Get-FileHash (Join-Path (Split-Path $Runner) 'WindEngine.Mod.DotNet.dll')).Hash
    cases = $cases } | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $out 'comparison.json')
$failed = @($cases.Keys | Where-Object { !$cases[$_].matched })
if ($failed.Count) { throw "CLR differences in $($failed -join ', '). See $out." }
Write-Output "Matched all $($cases.Count) assembly discovery cases."
if ($FrameworkCatalog) {
    dotnet build (Join-Path $PSScriptRoot 'CatalogReplay/CatalogReplay.csproj') @flags
    if ($LASTEXITCODE) { throw 'Framework catalog replay build failed.' }
    $packages = (dotnet nuget locals global-packages --list) -replace '^.*?: ', ''
    $inputs = Join-Path $packages 'microsoft.netcore.app.runtime.win-x64/10.0.15/runtimes/win-x64/lib/net10.0'
    dotnet --fx-version 10.0.15 (Join-Path $sdk 'bin/CatalogReplay/release/CatalogReplay.dll') $inputs (Join-Path $out 'framework')
    if ($LASTEXITCODE) { throw 'Framework assembly enumeration differed.' }
}
