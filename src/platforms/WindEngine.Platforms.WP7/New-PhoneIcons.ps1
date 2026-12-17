[CmdletBinding(DefaultParameterSetName='Single')]
param(
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory,ParameterSetName='Single')][string]$Source,
    [Parameter(Mandatory,ParameterSetName='Layers')][string]$Background,
    [Parameter(Mandatory,ParameterSetName='Layers')][string]$Foreground
)
$ErrorActionPreference = 'Stop'
$project = "$PSScriptRoot/../../../tools/WindEngine.Pack"
[string[]]$inputs = if ($PSCmdlet.ParameterSetName -eq 'Layers') { '--layers', $Background, $Foreground } else { $Source }
dotnet run --project "$project/WindEngine.Pack.csproj" -c Release -- app-icon @inputs $Destination wp7 app_icon
if ($LASTEXITCODE) { throw 'WindPack icon compilation failed.' }
