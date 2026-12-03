$ErrorActionPreference = 'Stop'
$oracle = Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj'
dotnet build (Join-Path $PSScriptRoot 'TypeInfoReflection.csproj') -c Release --nologo
if ($LASTEXITCODE) { throw 'Could not build the TypeInfo fixture.' }
dotnet build $oracle -c Release --nologo
if ($LASTEXITCODE) { throw 'Could not build the source Wind runner.' }

$fixture = Join-Path $PSScriptRoot 'bin/Release/net10.0/TypeInfoReflection.dll'
$runner = Join-Path $PSScriptRoot '../CoreClrOracle/bin/Release/net10.0/WindRunner.dll'
function Invoke-Probe([string[]]$Arguments) {
    $output = & dotnet @Arguments 2>&1
    @{ Exit = $LASTEXITCODE; Output = ($output -join "`n").Trim() }
}

foreach ($case in 'Identity', 'DeclaredMembers', 'Names', 'Interfaces', 'Shapes') {
    $clr = Invoke-Probe @($fixture, $case)
    $wind = Invoke-Probe @($runner, $fixture, 'Cases', $case, 'default')
    if ($clr.Exit -ne 0 -or $wind.Exit -ne 0 -or $clr.Output -cne $wind.Output) {
        throw "Mismatch for $case.`nCLR [$($clr.Exit)] $($clr.Output)`nWind [$($wind.Exit)] $($wind.Output)"
    }
    Write-Output "$case matched CoreCLR."
}

$clr = Invoke-Probe @($fixture, 'UnboundProperty')
$wind = Invoke-Probe @($runner, $fixture, 'Cases', 'UnboundProperty', 'default')
if ($clr.Exit -ne 0 -or $wind.Exit -eq 0 -or !$wind.Output.Contains("Unsupported mod call 'System.Int32 System.Environment::get_ProcessorCount()'")) {
    throw "Unexpected dispatch for UnboundProperty.`nCLR [$($clr.Exit)] $($clr.Output)`nWind [$($wind.Exit)] $($wind.Output)"
}
Write-Output 'UnboundProperty reached the existing dispatch restriction.'
