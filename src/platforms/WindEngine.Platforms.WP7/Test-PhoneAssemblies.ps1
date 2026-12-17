# ILBackport.Build preview.22's verify CLI omits Microsoft.Phone and Sensors.
# Use the same verifier with precisely the SDK references from Phone.props.
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][string]$PhoneRefs,
    [Parameter(Mandatory)][string[]]$Names
)
$ErrorActionPreference = 'Stop'
$sdk = ([xml](Get-Content "$PSScriptRoot/../../../build/WP7.props" -Raw)).Project.ItemGroup
$hostItems = ([xml](Get-Content "$PSScriptRoot/Phone.props" -Raw)).Project.ItemGroup
$framework = $sdk._PhoneSystem.Include.Split(';') + $hostItems._PhoneService.Include.Split(';')
$tools = "$Package/tools/net10.0"
$null = [Reflection.Assembly]::LoadFrom("$tools/Mono.Cecil.dll")
$type = [Reflection.Assembly]::LoadFrom("$tools/ILBackport.dll").GetType('Target', $true)
$verifier = $type.GetConstructors()[0].Invoke([object[]]@($null))
try {
    $verifier.Load($PhoneRefs, [string[]]$framework)
    $verifier.Load($Directory, $Names)
    foreach ($name in $Names) {
        foreach ($issue in $verifier.Verify($verifier.Assemblies[$name].MainModule)) {
            throw "Invalid WP7 SDK reference or unsafe IL in $name. $issue"
        }
    }
    "Checked $($Names.Count) assemblies against $($verifier.Assemblies['mscorlib'].Name) and WP7 phone services"
} finally { $verifier.Dispose() }
