$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.Parent.FullName
$work = Join-Path $repo 'artifacts/standalone-contracts/marshal-edges'
$runner = Join-Path $work 'runner'
$guest = Join-Path $work 'guest'
dotnet build (Join-Path $PSScriptRoot '../../CoreClrOracle/WindRunner.csproj') -c Release -o $runner --artifacts-path (Join-Path $work 'sdk') -v:q
if ($LASTEXITCODE) { throw 'Could not build the VM comparison runner.' }
dotnet build (Join-Path $PSScriptRoot 'Edges.csproj') -c Release -o $guest --artifacts-path (Join-Path $work 'guest-sdk') -v:q
if ($LASTEXITCODE) { throw 'Could not build the Marshal edge fixture.' }
dotnet "$guest/Edges.dll"
if ($LASTEXITCODE) { throw 'Desktop CLR marshalling assertions failed.' }
foreach ($test in 'ObjectDestination', 'AliasedFields', 'ShortRegion', 'ReleasedRegion') {
    $diagnostics = dotnet "$runner/WindRunner.dll" "$guest/Edges.dll" MarshalEdges.Program $test default 2>&1
    $code = $LASTEXITCODE
    $expected = switch ($test) {
        'ShortRegion' { 'Access outside the guest memory region.' }
        'ReleasedRegion' { 'Guest heap memory has been released.' }
    }
    $actual = $diagnostics -join [Environment]::NewLine
    if ($expected) {
        if ($code -eq 0 -or !$actual.Contains("VmFaultException: $expected")) { throw "$test failed: $actual" }
    } elseif ($code -ne 0) { throw "$test failed: $actual" }
    Write-Output "$test passed"
}
