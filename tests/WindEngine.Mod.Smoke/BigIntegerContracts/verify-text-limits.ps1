#Requires -Version 7.4
param(
    [Parameter(Mandatory)] [string]$Runner,
    [Parameter(Mandatory)] [string]$Guest,
    [string]$Dotnet = 'dotnet'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$small = @(& $Dotnet $Runner $Guest TextLimits SmallExponents extended)
if ($LASTEXITCODE -ne 0 -or ($small -join '|') -cne '1000|False|True') {
    throw "Unexpected bounded exponent result: $small"
}
foreach ($selector in 'CompactExponent', 'GenericUtf8Exponent', 'CompositePrecision') {
    $log = & $Dotnet $Runner $Guest TextLimits $selector extended 2>&1 | Out-String
    if ($LASTEXITCODE -eq 0 -or $log -cnotmatch 'VmLimitException: (BigInteger operation|Numeric format precision) exceeds') {
        throw "Expected the interpreter's numeric limit in $selector. $log"
    }
}
Write-Output 'BigInteger text limits: PASS'
