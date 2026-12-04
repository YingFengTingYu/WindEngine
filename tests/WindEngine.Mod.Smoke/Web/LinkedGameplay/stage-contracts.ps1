#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$WindRunner,
    [Parameter(Mandatory)][string]$MethodBodiesCases,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string[]]$ResourceCases,
    [string[]]$BrowserResourceCases,
    [string]$X86Dotnet = (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'dotnet/dotnet.exe')
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$tests = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$runner = (Resolve-Path -LiteralPath $WindRunner).Path
$desktopHosts = [ordered]@{
    x64 = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    x86 = (Resolve-Path -LiteralPath $X86Dotnet).Path
}
. (Join-Path $PSScriptRoot '../RuntimeOperations/case-list.ps1')

foreach ($architecture in $desktopHosts.Keys) {
    $info = @(& $desktopHosts[$architecture] --info)
    if ($LASTEXITCODE -or ($info -join "`n") -notmatch "Architecture:\s+$architecture") {
        throw "Expected a Windows $architecture .NET host."
    }
    $info | Set-Content -LiteralPath "$out/$architecture.desktop-info.txt"
}

$raw = Join-Path $out 'raw'
& "$tests/LinkedModGameplay/verify-resource-module-clr4.ps1" -OutputDirectory $raw -ClrOnly | Out-Host
$rawGuest = Join-Path $raw 'ResourceModuleProbe.dll'
$rawFiles = @('ResourceModuleManifest.dll', 'ResourceModuleCode.netmodule', 'awards.txt', 'other.txt')

$generic = Join-Path $out 'generic'
& "$tests/FrameworkGenericReflection/verify.ps1" -OutputDirectory $generic -OracleOnly | Out-Host
$genericGuest = Join-Path $generic 'FrameworkGenericProbe.dll'
$genericConfig = Join-Path $generic 'Probe.net10.runtimeconfig.json'

$numeric = [IO.Directory]::CreateDirectory((Join-Path $out 'numeric')).FullName
$numericGuest = Join-Path $numeric 'NumericOperations.dll'
$ilasm = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/ilasm.exe'
& $ilasm /exe "/output:$numericGuest" "$tests/NumericOperations/NumericOperations.il" *> "$numeric/ilasm.log"
if ($LASTEXITCODE) { throw "Numeric IL assembly failed. See $numeric/ilasm.log." }

function New-Adapter([string]$Guest, [string]$Type, [string]$Selector) {
    $adapter = Join-Path (Split-Path -LiteralPath $Guest) "$Selector.adapter.dll"
    dotnet $runner --emit-adapter $Guest $Type $Selector $adapter | Out-Host
    if ($LASTEXITCODE) { throw "Could not adapt $Type/$Selector." }
    $adapter
}

function Get-DesktopStdout([string]$HostPath, [string]$Log, [string[]]$Arguments) {
    $errorLog = "$Log.stderr.log"
    & $HostPath @Arguments 1> $Log 2> $errorLog
    if ($LASTEXITCODE -or (Get-Item -LiteralPath $errorLog).Length -or !(Get-Item -LiteralPath $Log).Length) {
        throw "Desktop CLR did not produce clean stdout. See $Log and $errorLog."
    }
}

$rawAdapter = New-Adapter $rawGuest 'ResourceModuleProbe' 'Inspect'
$numericAdapters = [ordered]@{}
foreach ($selector in 'MixedComparisons', 'MixedArithmetic', 'Unordered') {
    $numericAdapters[$selector] = New-Adapter $numericGuest 'NumericOperations' $selector
}
$genericAdapters = [ordered]@{}
foreach ($selector in 'ClosedTypes', 'OpenTypes', 'Constraints', 'Collections', 'Structs') {
    $genericAdapters[$selector] = New-Adapter $genericGuest 'Probe' $selector
}

$methodRows = @(Read-ContractCaseList $MethodBodiesCases)
if (!$methodRows.Count) { throw 'The MethodBodies list is empty.' }
$receipt = [ordered]@{}
foreach ($target in 'x64', 'x86', 'browser') {
    $arch = if ($target -eq 'browser') { 'x86' } else { $target }
    $directory = [IO.Directory]::CreateDirectory((Join-Path $out $target)).FullName
    $caseList = Join-Path $directory 'cases.tsv'
    function To-Relative([string]$Path) { [IO.Path]::GetRelativePath($directory, $Path).Replace('\', '/') }

    function Write-Row($Name, $Guest, $Adapter, $Profile, $Expected, $Extras) {
        $columns = @($Name, (To-Relative $Guest), (To-Relative $Adapter), $Profile, (To-Relative $Expected))
        foreach ($extra in $Extras) { $columns += "$($extra.packagePath)=$(To-Relative $extra.path)" }
        $columns -join "`t"
    }

    $rows = @(
        foreach ($row in $methodRows) {
            Write-Row $row.name $row.packageFiles[0].path $row.adapter.path $row.profile $row.expected.path ($row.packageFiles | Select-Object -Skip 1)
        }
        $rawExtras = @(foreach ($file in $rawFiles) { @{ packagePath = $file; path = Join-Path $raw $file } })
        Write-Row 'RawResourceModules/Inspect' $rawGuest $rawAdapter 'default' "$raw/raw-module.$arch.clr4.log" $rawExtras
        foreach ($selector in $numericAdapters.Keys) {
            $expected = Join-Path $numeric "$arch.$selector.stdout.log"
            if ($target -ne 'browser') {
                Get-DesktopStdout $desktopHosts[$arch] $expected @('exec', '--runtimeconfig', $genericConfig, $numericGuest, $selector)
            }
            Write-Row "NumericOperations-net10.0/$selector" $numericGuest $numericAdapters[$selector] 'default' $expected @()
        }
        foreach ($selector in $genericAdapters.Keys) {
            $expected = Join-Path $generic "$arch.$selector.stdout.log"
            if ($target -ne 'browser') {
                Get-DesktopStdout $desktopHosts[$arch] $expected @('exec', '--runtimeconfig', $genericConfig, $genericGuest, $selector)
            }
            Write-Row "FrameworkGenericReflection-net10.0/$selector" $genericGuest $genericAdapters[$selector] 'default' $expected @()
        }
        $resourceLists = if ($target -eq 'browser' -and $PSBoundParameters.ContainsKey('BrowserResourceCases')) {
            $BrowserResourceCases
        } else { $ResourceCases }
        foreach ($source in $resourceLists) {
            foreach ($row in (Read-ContractCaseList $source)) {
                Write-Row $row.name $row.packageFiles[0].path $row.adapter.path $row.profile $row.expected.path ($row.packageFiles | Select-Object -Skip 1)
            }
        }
    )
    $rows | Set-Content -LiteralPath $caseList -Encoding utf8
    $receipt[$target] = [ordered]@{
        manifest = $caseList; sha256 = (Get-FileHash -LiteralPath $caseList).Hash
        cases = @(Read-ContractCaseList $caseList)
    }
    Write-Output "Staged $($rows.Count) cases for $target in $caseList."
}
$receipt | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $out 'inputs.json') -Encoding utf8
