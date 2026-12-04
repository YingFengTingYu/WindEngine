param([string]$OutputDirectory, [string]$Runner)

$ErrorActionPreference = 'Stop'
if (!$OutputDirectory) { $OutputDirectory = "$PSScriptRoot/../../../artifacts/mod-non-cls-exceptions" }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$raw = Join-Path $out 'RawSignals.dll'
$ilasm = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/ilasm.exe'
& $ilasm /dll "/output:$raw" "$PSScriptRoot/RawSignals.il" *> "$out/ilasm.log"
if ($LASTEXITCODE) { throw "Building RawSignals.dll failed. See $out/ilasm.log." }
$flags = @('--artifacts-path', "$out/sdk", '-c', 'Release', '-m:1', '--nologo', '-v:q')
dotnet build "$PSScriptRoot/NonClsExceptions.csproj" @flags "-p:RawSignalsPath=$raw"
if ($LASTEXITCODE) { throw 'Building the gameplay and legacy DLLs failed.' }
dotnet build "$PSScriptRoot/VisualBasic/VisualBasicSignals.vbproj" @flags "-p:RawSignalsPath=$raw"
if ($LASTEXITCODE) { throw 'Building the Visual Basic gameplay DLL failed.' }
if (!$Runner) {
    dotnet build "$PSScriptRoot/../CoreClrOracle/WindRunner.csproj" @flags
    if ($LASTEXITCODE) { throw 'Building the interpreter failed.' }
    $Runner = "$out/sdk/bin/WindRunner/release/WindRunner.dll"
}

$cases = 'CatchAndScore', 'FilterAndRethrow', 'ExplicitWrapper', 'ReflectionAndDispatch', 'OrdinaryExceptions',
    'BoxedPayload', 'TypedCatches', 'DeclinedFilter', 'BoundaryAndIdentity'
$vbCases = 'AwardCoins', 'ErrorLines', 'ResumeScoring', 'NumberAndRecovery', 'CapturedNumbers', 'AssignedNumbers',
    'RaisedAward', 'ErrorStatement', 'GuestMetadata', 'PropertyOverrides', 'InheritedNumbers', 'BuiltInMetadata', 'SessionState'
foreach ($framework in 'net10.0', 'net11.0') {
    $dir = "$out/sdk/bin/NonClsExceptions/release_$framework"
    & "$PSScriptRoot/../CoreClrOracle/compare-guest.ps1" -Guest "$dir/NonClsExceptions.dll" -GuestType SignalRules -Runner $Runner `
        -Dependencies "$dir/RawSignals.dll", "$dir/Legacy.dll" -Cases $cases -OutputDirectory "$out/$framework"
    $vb = "$out/sdk/bin/VisualBasicSignals/release_$framework"
    & "$PSScriptRoot/../CoreClrOracle/compare-guest.ps1" -Guest "$vb/VisualBasicSignals.dll" -GuestType VisualBasicRules -Runner $Runner `
        -Dependencies "$vb/RawSignals.dll" -Cases $vbCases -OutputDirectory "$out/$framework-vb"
    $expected = [IO.File]::ReadAllLines("$out/$framework-vb/SessionState.clr.stdout.log")
    $actual = @(dotnet $Runner "$vb/VisualBasicSignals.dll" VisualBasicRules SessionState default "$vb/RawSignals.dll" --repeat --verify-vb-error)
    if ($LASTEXITCODE -or ![Linq.Enumerable]::SequenceEqual([string[]]$actual, [string[]]($expected + $expected))) {
        throw "VB error state leaked between $framework mod sessions."
    }
    [IO.File]::WriteAllLines("$out/$framework-vb/SessionState.repeat.log", [string[]]$actual)
}
