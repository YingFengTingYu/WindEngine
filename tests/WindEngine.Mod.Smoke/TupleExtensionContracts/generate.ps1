#Requires -Version 7.4
param([Parameter(Mandatory)][string]$OutputFile)

$ErrorActionPreference = 'Stop'

function Get-TupleType([string]$Family, [int]$Width) {
    $fields = @('int') * [Math]::Min(7, $Width)
    if ($Width -gt 7) { $fields += Get-TupleType $Family ($Width - 7) }
    "$Family<$($fields -join ', ')>"
}

function Get-TupleConstructor([string]$Family, [int]$Width, [int]$First = 1) {
    $last = $First + [Math]::Min($Width, 7) - 1
    $arguments = @($First..$last)
    if ($Width -gt 7) { $arguments += Get-TupleConstructor $Family ($Width - 7) ($last + 1) }
    "new $(Get-TupleType $Family $Width)($($arguments -join ', '))"
}

$methods = [Collections.Generic.List[string]]::new()
$selectors = [Collections.Generic.List[string]]::new()
foreach ($api in 'Deconstruct', 'ToValueTuple', 'ToTuple') {
    foreach ($width in 1..21) {
        $name = $api + $width.ToString('D2')
        $selectors.Add($name)
        $methods.Add("    public static void $name()")
        $methods.Add('    {')
        $family = if ($api -eq 'ToTuple') { 'ValueTuple' } else { 'Tuple' }
        $methods.Add("        var source = $(Get-TupleConstructor $family $width);")
        if ($api -eq 'Deconstruct') {
            $outputs = (1..$width | ForEach-Object { "out int item$_" }) -join ', '
            $methods.Add("        TupleExtensions.Deconstruct(source, $outputs);")
            foreach ($position in 1..$width) { $methods.Add("        Console.WriteLine(item$position);") }
        }
        else {
            $methods.Add("        var result = TupleExtensions.$api(source);")
            foreach ($position in 1..$width) {
                $rest = 'Rest.' * [Math]::Floor(($position - 1) / 7)
                $item = 1 + ($position - 1) % 7
                $methods.Add("        Console.WriteLine(result.${rest}Item$item);")
            }
        }
        $methods.Add('    }')
        $methods.Add('')
    }
}

$selectors.AddRange([string[]]@('StructCopies', 'SubclassIndexers', 'AliasedOutputs', 'NullSources'))
$dispatch = $selectors | ForEach-Object { "            case nameof($_): $_(); break;" }
$lines = @(
    'using System;'
    ''
    'public static partial class TupleExtensionContracts'
    '{'
    '    public static void Main(string[] args)'
    '    {'
    '        switch (args[0])'
    '        {'
    $dispatch
    '            default: throw new ArgumentException(args[0]);'
    '        }'
    '    }'
    ''
    $methods
    '}'
)
[IO.File]::WriteAllLines([IO.Path]::GetFullPath($OutputFile), [string[]]$lines)
