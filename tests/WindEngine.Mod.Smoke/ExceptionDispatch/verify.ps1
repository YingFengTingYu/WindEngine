param([string]$OutputDirectory, [string]$ModPackageVersion)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-exception-dispatch' }
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $output 'sdk'
$build = @('--artifacts-path', $sdk, '-c', 'Release', '-m:1', '--nologo', '-v:q')
dotnet build (Join-Path $PSScriptRoot 'ExceptionDispatch.csproj') @build
if ($LASTEXITCODE) { throw 'Building the exception DLL failed.' }
$package = @()
if ($ModPackageVersion) { $package = @("-p:ModPackageVersion=$ModPackageVersion") }
dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') @build @package
if ($LASTEXITCODE) { throw 'Building the mod host failed.' }

$fixture = Join-Path $sdk 'bin/ExceptionDispatch/release/ExceptionDispatch.dll'
$pdb = [IO.Path]::ChangeExtension($fixture, '.pdb')
$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
$cases = @(
    @{ method = 'Run'; option = 'run'; check = 'filter=Explode,Test' },
    @{ method = 'SetTrace'; option = 'set'; check = 'remote-thrown=True/SetTrace' },
    @{ method = 'TaskTrace'; option = 'tasks'; check = 'task=Explode,TaskTrace,ReadFault/True' },
    @{ method = 'NestedRethrow'; option = 'rethrow'; check = 'rethrow=Escape,Forward,NestedRethrow' }
)
foreach ($case in $cases) {
    $method = $case.method
    $expected = @(dotnet $fixture $case.option)
    if ($LASTEXITCODE -or $case.check -cnotin $expected) { throw "Unexpected CLR reference output for $method ($expected)." }
    $actual = @(dotnet $runner $fixture TraceCases $method default $pdb)
    $expected | Set-Content -LiteralPath (Join-Path $output "$method.clr.log")
    $actual | Set-Content -LiteralPath (Join-Path $output "$method.wind.log")
    if ($LASTEXITCODE -or ($actual -join "`n") -cne ($expected -join "`n")) { throw "Guest stack differs in $method. See $output." }
    Write-Output "$method matched all $($expected.Count) CLR observations."
}
[ordered]@{
    guestSha256 = (Get-FileHash $fixture).Hash
    symbolsSha256 = (Get-FileHash $pdb).Hash
    backendSha256 = (Get-FileHash (Join-Path (Split-Path $runner) 'WindEngine.Mod.DotNet.dll')).Hash
    comparedMethods = @($cases.method)
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $output 'comparison.json')
