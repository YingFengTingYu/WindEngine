param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/standalone-contracts/marshal-ownership' }
$out = (New-Item -ItemType Directory -Force $OutputDirectory).FullName
dotnet build (Join-Path $PSScriptRoot 'MarshalOwnership.csproj') -c Release --nologo -v:q --artifacts-path "$out/sdk" -o "$out/guest"
if ($LASTEXITCODE) { throw 'Building the ownership fixture failed.' }
dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') -c Release --nologo -v:q --artifacts-path "$out/sdk" -o "$out/runner"
if ($LASTEXITCODE) { throw 'Building the VM runner failed.' }
foreach ($case in 'Borrowed','Rollback','Reallocate','Replace','FreeOwner') {
    $report = & dotnet "$out/runner/WindRunner.dll" "$out/guest/MarshalOwnership.dll" MarshalOwnership.OwnershipCases $case default 2>&1
    $exitCode = $LASTEXITCODE
    $report | Set-Content "$out/$case.log"
    if ($case -in 'Replace','FreeOwner') {
        if ($exitCode -eq 0 -or !($report -match 'Guest heap memory has been released')) { throw "Unexpected VM outcome in $case." }
        Write-Output "$case verified release of the prior allocation."
    } else {
        if ($exitCode) { throw "Ownership assertion failed in $case. See $out/$case.log." }
        Write-Output "$case passed."
    }
}
