param(
    [Parameter(Mandatory)][string]$Runner,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$ExistingFixtures,
    [string]$NativePlayer,
    [string]$BrowserBundle,
    [string]$ClrHost = 'dotnet',
    [string]$WindHost = $ClrHost
)

$ErrorActionPreference = 'Stop'
$tests = (Get-Item $PSScriptRoot).Parent.FullName
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$fixtureRoot = if ($ExistingFixtures) { (Resolve-Path -LiteralPath $ExistingFixtures).Path } else { $out }
$sdk = Join-Path $fixtureRoot 'fixture-sdk'
$globals = Join-Path $fixtureRoot 'BinderLookupGlobals.dll'
if (!$ExistingFixtures) {
    $ilasm = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/ilasm.exe'
    & $ilasm /dll "/output:$globals" "$tests/BinderLookup/Globals.il" > "$out/ilasm.log"
    if ($LASTEXITCODE) { throw 'Could not assemble the module containing the global overloads.' }
}

$projects = [ordered]@{
    BinderLookup = @{ Type = 'Cases'; Selectors = @('Methods','Constructors','Properties','Modules','Framework','Exceptions','DefaultLookup') }
    BinderConversions = @{ Type = 'BinderConversionCases'; Selectors = @('Methods','RefArguments','Exceptions','Constructors','Fields','Properties','ArrayMembers','DirectOverloads') }
    BinderInvocation = @{ Type = 'BinderInvocationCases'; Selectors = @('RewardRules','Construction','FieldsAndProperties','Failures') }
    BinderModifiers = @{ Type = 'ModifierCases'; Selectors = @('Values','Defaults','Selection','Invocation') }
    DefaultBinder = @{ Type = 'DefaultBinderCases'; Selectors = @('Identity','MethodChoices','BindValues','OptionalValues','ParamArrayChoices','BindNamedValues','FieldChoices','PropertyChoices') }
}

$suites = foreach ($project in $projects.Keys) {
    if (!$ExistingFixtures) {
        & dotnet build "$tests/$project/$project.csproj" -c Release -m:1 --nologo -v:q --artifacts-path $sdk `
            "-p:BinderLookupGlobals=$globals" > "$out/$project.build.log"
        if ($LASTEXITCODE) { throw "Failed to build $project. See $out/$project.build.log." }
    }
    foreach ($framework in 'net10.0','net11.0') {
        $suite = $projects[$project].Clone()
        $suite.Framework = $framework
        $suite.Name = "$project-$framework"
        $suite.Guest = Join-Path $sdk "bin/$project/release_$framework/$project.dll"
        if ($project -eq 'BinderLookup') { $suite.Dependency = $globals }
        $suite
    }
}
if ($BrowserBundle) {
    & "$tests/Web/RuntimeOperations/prepare.ps1" -Runner $Runner -OutputDirectory $BrowserBundle -Suites $suites
}

foreach ($suite in $suites) {
    $options = @{ ClrHost = $ClrHost; WindHost = $WindHost }
    if ($suite.Dependency) { $options.Dependencies = @($suite.Dependency) }
    if ($NativePlayer) { $options.NativePlayer = $NativePlayer }
    & "$tests/CoreClrOracle/compare-guest.ps1" -Runner $Runner -Guest $suite.Guest -GuestType $suite.Type `
        -Cases $suite.Selectors -OutputDirectory (Join-Path $out $suite.Name) @options
}
