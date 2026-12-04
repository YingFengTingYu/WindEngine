#Requires -Version 7.4
param(
    [string]$OutputDirectory,
    [string]$Runner,
    [string]$X86Dotnet = (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'dotnet/dotnet.exe'),
    [switch]$CompareLeanClr
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$oracle = Join-Path $PSScriptRoot '../CoreClrOracle'
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/span-references/verification' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$flags = @('-c', 'Release', '-m:1', '--nologo', '-v:q', '-p:NuGetAudit=false')

dotnet build (Join-Path $PSScriptRoot 'SpanReferenceProbe.csproj') --artifacts-path "$out/sdk" @flags
if ($LASTEXITCODE) { throw 'Building the span reference guest failed.' }
$guest = "$out/sdk/bin/SpanReferenceProbe/release_net10.0/SpanReferenceProbe.dll"
$net11Guest = "$out/sdk/bin/SpanReferenceProbe/release_net11.0/SpanReferenceProbe.dll"
if (!$Runner) {
    dotnet build (Join-Path $oracle 'WindRunner.csproj') --artifacts-path "$out/sdk" @flags
    if ($LASTEXITCODE) { throw 'Building the source runner failed.' }
    $Runner = "$out/sdk/bin/WindRunner/release/WindRunner.dll"
}
$Runner = (Resolve-Path -LiteralPath $Runner).Path
$dotnetX64 = (Get-Command dotnet).Source
$hosts = [ordered]@{ x64 = $dotnetX64; x86 = (Resolve-Path -LiteralPath $X86Dotnet).Path }

$cases = 'ArraySlice', 'InteriorEmpty', 'EndEmpty', 'DefaultViews', 'EmptyArray', 'StackAllocation',
    'ReadOnlyArray', 'ReadOnlyString', 'ReferenceFields', 'RawByteView', 'ReadOnlyRawByteView', 'RawEmptyViews',
    'PinControl', 'NullCheckControl', 'NullIdentityControl', 'StringCastTerminator'
$extra = 'InlineBuffer', 'SingleSlotTail', 'CovariantArray', 'PointerAlias', 'ReverseSlices', 'NativePointerSlots', 'SpanIndexSingleValue'
$unsafeCases = 'SubtractElements', 'SubtractBackings', 'BitCastDescriptors', 'AddNativeOffsets'
$defenses = [ordered]@{
    EndByteStoreDefense = 'Access outside the guest memory region'
    ExpiredStackReadDefense = 'Guest stack memory has left its frame'
    ExpiredPointerSlotDefense = 'Guest stack memory has left its frame'
    ImmutableStringStoreDefense = 'Cannot write through a read-only guest address'
    CovariantStoreDefense = 'System.ArrayTypeMismatchException'
    ReferencePointerDefense = 'Reference-containing array storage has no transferable bytes'
    SubtractRegionDefense = 'Access outside the guest memory region'
    BitCastWidthDefense = 'Unsafe.BitCast span exceeds the source byte region'
    BitCastReadonlyDefense = 'Cannot write through a read-only guest address'
    AddRvaStoreDefense = 'The metadata buffer is read-only'
    StringCastInteriorDefense = 'Access outside the guest memory region'
    StringCastTerminatorWriteDefense = 'Cannot write through a read-only guest address'
}

foreach ($architecture in $hosts.Keys) {
    $dotnet = $hosts[$architecture]
    $hostInfo = & $dotnet --info
    if ($LASTEXITCODE -or ($hostInfo -join "`n") -notmatch "Architecture:\s+$architecture\b") {
        throw "Expected the $architecture .NET host at $dotnet."
    }
    $compare = @{ Guest = $guest; GuestType = 'SpanReferenceProbe'; Runner = $Runner; ClrHost = $dotnet }
    & (Join-Path $oracle 'compare-guest.ps1') @compare -Cases $cases -OutputDirectory "$out/$architecture" `
        -CompareLeanClr:($CompareLeanClr -and $architecture -eq 'x64')
    & (Join-Path $oracle 'compare-guest.ps1') @compare -Cases ($extra + $unsafeCases) -OutputDirectory "$out/$architecture/additional"
    $compare.Guest = $net11Guest
    & (Join-Path $oracle 'compare-guest.ps1') @compare -Cases $unsafeCases -OutputDirectory "$out/$architecture/net11"

    foreach ($case in $defenses.Keys) {
        $log = "$out/$architecture/$case"
        & $dotnet $Runner $guest 'SpanReferenceProbe' $case 'default' 1> "$log.stdout.log" 2> "$log.stderr.log"
        if (!$LASTEXITCODE -or !(Select-String -LiteralPath "$log.stderr.log" -SimpleMatch $defenses[$case] -Quiet)) {
            throw "Unexpected Wind result for $case. See $log.stderr.log."
        }
    }
    Write-Output "$architecture verified $($cases.Count + $extra.Count + 2 * $unsafeCases.Count) CLR cases and $($defenses.Count) Wind address defenses."
}
